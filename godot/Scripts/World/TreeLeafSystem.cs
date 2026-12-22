using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Padajúce listy okolo hráča: keď sa hráč (auto aj pešo — sleduje sa kamera)
/// priblíži k listnatému stromu na ~35 m, z koruny sa občas odtrhnú listy,
/// ktoré poletujú dolu (kývanie + rotácia), na teréne 10 s odpočívajú a potom
/// zatroskotajú preč. Všetko lieta v jednom MultiMeshe (strop 200 aktívnych
/// listov), dotaz na blízke stromy beží štvrtsekundovo z jemnej mriežky —
/// systém takmer nestojí za nič.
/// </summary>
public partial class TreeLeafSystem : Node3D
{
    private readonly struct Spot
    {
        public readonly Vector3 Pos;   // päta stromu
        public readonly float R;       // polomer koruny
        public readonly float Top;     // výška koruny nad pätou
        public Spot(Vector3 pos, float r, float top) { Pos = pos; R = r; Top = top; }
    }

    private struct Leaf
    {
        public bool Resting;
        public Vector3 Pos, Vel;
        public float Phase, Sway, Spin, RotY, RotX, Age, Size, GroundY;
        public Color Col;
        public int Ver;   // verzia transformu (rastie len keď sa list naozaj hýbe)
    }

    private const int Pool = 200;
    private const float Radius = 35f;
    private const float Cell = 35f;
    private const float RestTime = 10f;

    private HeightField _hf;
    private Spot[] _spots = System.Array.Empty<Spot>();
    private readonly Dictionary<long, List<int>> _grid = new();
    private readonly List<int> _near = new();
    private readonly List<int> _active = new();
    private readonly Stack<int> _free = new();
    private readonly Leaf[] _leaves = new Leaf[Pool];
    // pamäť MultiMeshu: ktorý list a aká verzia transformu je v slote n
    private readonly int[] _slotLeaf = new int[Pool];
    private readonly int[] _slotVer = new int[Pool];
    private int _verSeq;
    private readonly RandomNumberGenerator _rng = new() { Seed = 991 };
    private MultiMesh _mm;
    private float _queryT = 99f, _spawnT;

    /// <summary>Polohy stromov vezme VegetationBuilder, materiál zdieľa s korunami.</summary>
    public void Init(HeightField hf, List<(Vector3 Pos, float R, float Top)> spots, Material mat)
    {
        _hf = hf;
        _spots = new Spot[spots.Count];
        for (int i = 0; i < spots.Count; i++)
        {
            _spots[i] = new Spot(spots[i].Pos, spots[i].R, spots[i].Top);
            long key = Key(Mathf.FloorToInt(spots[i].Pos.X / Cell), Mathf.FloorToInt(spots[i].Pos.Z / Cell));
            if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<int>();
            list.Add(i);
        }
        for (int i = 0; i < Pool; i++) { _free.Push(i); _slotLeaf[i] = -1; }

        _mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = LeafQuad(),
            InstanceCount = Pool,
            VisibleInstanceCount = 0,
        };
        AddChild(new MultiMeshInstance3D
        {
            Name = "PadajuceListy",
            Multimesh = _mm,
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            // listy lietajú po celej mape — veľké AABB vypne zlé ocurlenie
            CustomAabb = new Aabb(new Vector3(-200000f, -500f, -200000f), new Vector3(400000f, 2000f, 400000f)),
        });
    }

    public override void _Process(double dtD)
    {
        if (_spots.Length == 0 || _mm == null) return;
        float dt = (float)dtD;
        var cam = GetViewport().GetCamera3D();
        if (cam == null) return;

        // poloha hráča = kamera (nasleduje auto aj pešieho)
        Vector2 p = new(cam.GlobalPosition.X, cam.GlobalPosition.Z);
        _queryT += dt;
        if (_queryT > 0.25f) { _queryT = 0f; Query(p); }

        _spawnT += dt;
        if (_spawnT > 0.4f && _near.Count > 0 && _active.Count < Pool - 6)
        {
            _spawnT = 0f;
            for (int k = 0; k < 2; k++)
            {
                var s = _spots[_near[_rng.RandiRange(0, _near.Count - 1)]];
                for (int n = 0; n < 3; n++) Spawn(s);
            }
        }

        Tick(dt);
    }

    /// <summary>Blízke stromy z 3×3 okolia hráčovej mriežky.</summary>
    private void Query(Vector2 p)
    {
        _near.Clear();
        int cx = Mathf.FloorToInt(p.X / Cell), cz = Mathf.FloorToInt(p.Y / Cell);
        for (int x = cx - 1; x <= cx + 1; x++)
            for (int z = cz - 1; z <= cz + 1; z++)
            {
                if (!_grid.TryGetValue(Key(x, z), out var list)) continue;
                foreach (int i in list)
                {
                    var s = _spots[i];
                    float dx = s.Pos.X - p.X, dz = s.Pos.Z - p.Y;
                    if (dx * dx + dz * dz <= Radius * Radius) _near.Add(i);
                }
            }
    }

    private void Spawn(Spot s)
    {
        if (_free.Count == 0) return;
        int idx = _free.Pop();
        float a = _rng.Randf() * Mathf.Tau;
        float rr = Mathf.Sqrt(_rng.Randf()) * s.R * 0.9f;
        var pos = new Vector3(s.Pos.X + Mathf.Cos(a) * rr,
                              s.Pos.Y + s.Top - _rng.RandfRange(0.4f, 2.2f),
                              s.Pos.Z + Mathf.Sin(a) * rr);
        _leaves[idx] = new Leaf
        {
            Pos = pos,
            GroundY = _hf.GetHeight(pos.X, pos.Z),
            Vel = new Vector3(_rng.RandfRange(-0.3f, 0.3f), -0.2f, _rng.RandfRange(-0.3f, 0.3f)),
            Phase = _rng.Randf() * Mathf.Tau,
            Sway = _rng.RandfRange(2.2f, 3.6f),
            Spin = _rng.RandfRange(-3f, 3f),
            Size = _rng.RandfRange(0.14f, 0.22f),
            //list z korony: mierne žltozelený, per-list variácia
            Col = new Color(0.10f, 0.17f, 0.05f).Lightened(_rng.RandfRange(-0.02f, 0.10f)),
            Ver = ++_verSeq,
        };
        _active.Add(idx);
    }

    /// <summary>Fyzika poletovania + kompaktný zápis aktívnych listov do MultiMeshu.</summary>
    private void Tick(float dt)
    {
        int n = 0;
        for (int i = _active.Count - 1; i >= 0; i--)
        {
            int idx = _active[i];
            ref Leaf l = ref _leaves[idx];
            if (l.Resting)
            {
                l.Age += dt;
                if (l.Age >= RestTime)
                {
                    _active.RemoveAt(i);
                    _free.Push(idx);
                    continue;
                }
            }
            else
            {
                // list lieta — terminálna rýchlosť ~1,6 m/s, kývanie do strán
                l.Phase += dt * l.Sway;
                l.Vel.Y = Mathf.Max(l.Vel.Y - 2.4f * dt, -1.6f);
                var sway = new Vector3(Mathf.Cos(l.Phase), 0f, Mathf.Sin(l.Phase * 0.77f)) * 0.5f;
                l.Pos += (l.Vel + sway) * dt;
                l.RotY += l.Spin * dt;
                l.RotX = Mathf.Sin(l.Phase * 0.9f) * 1.2f;
                if (l.Pos.Y <= l.GroundY + 0.02f)
                {
                    l.Pos.Y = l.GroundY + 0.02f;
                    l.Resting = true;
                    l.Age = 0f;
                    l.RotX = 0f;
                }
            }
            // list, ktorý leží a nezoskrtené, sa nemení — zápis do MultiMeshu
            // preskočíme, ak slot n už drží jeho aktuálny transform aj farbu
            bool moving = !l.Resting || l.Age > RestTime - 1.2f;
            if (moving) l.Ver = ++_verSeq;
            bool sameLeaf = _slotLeaf[n] == idx;
            if (!sameLeaf || _slotVer[n] != l.Ver)
            {
                float s = l.Size;
                if (l.Resting && l.Age > RestTime - 1.2f)
                    s *= Mathf.Max((RestTime - l.Age) / 1.2f, 0.05f);   // zoskrtenie na konci
                var basis = new Basis(Vector3.Up, l.RotY) * new Basis(Vector3.Right, l.RotX);
                _mm.SetInstanceTransform(n, new Transform3D(basis.Scaled(new Vector3(s, s, s)), l.Pos));
                _slotVer[n] = l.Ver;
            }
            if (!sameLeaf)
            {
                _mm.SetInstanceColor(n, l.Col);
                _slotLeaf[n] = idx;
            }
            n++;
        }
        _mm.VisibleInstanceCount = n;
    }

    private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

    /// <summary>Jeden list = malý kváder 1×1 s bielym vertex colorom (farba príde
    /// per-inštancia z MultiMeshu) a UV na alfa textúru listu.</summary>
    private static Mesh LeafQuad()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetNormal(Vector3.Up);
        st.SetColor(Colors.White);
        st.SetUV(new Vector2(0, 0)); st.AddVertex(new Vector3(-0.5f, 0f, -0.5f));
        st.SetUV(new Vector2(1, 0)); st.AddVertex(new Vector3(0.5f, 0f, -0.5f));
        st.SetUV(new Vector2(1, 1)); st.AddVertex(new Vector3(0.5f, 0f, 0.5f));
        st.SetUV(new Vector2(0, 1)); st.AddVertex(new Vector3(-0.5f, 0f, 0.5f));
        st.AddIndex(0); st.AddIndex(1); st.AddIndex(2);
        st.AddIndex(0); st.AddIndex(2); st.AddIndex(3);
        return st.Commit();
    }
}
