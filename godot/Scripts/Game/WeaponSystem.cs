using System;
using Godot;

namespace Kruhac;

/// <summary>
/// Zbrane pešieho režimu: 5 zbraní, zásobník/reload, raycast zásah chodcov,
/// stopa strely a úsťový záblesk. Port tabuľky WEAPONS z src/game/weapons.js.
/// </summary>
public partial class WeaponSystem : Node3D
{
    public sealed class Def
    {
        public string Id = "", Name = "";
        public int Mag, Reserve;
        public float Rpm, Damage, Range, Spread, Recoil, Reload;
        public bool Auto;
        public Color Tint = Colors.White;
        /// <summary>Pozícia ústia hlavne v priestore viewmodelu (záblesk + zvuk).</summary>
        public Vector3 Muzzle;
    }

    public static readonly Def[] Defs =
    {
        new() { Id = "9mm", Name = "9MM", Mag = 17, Reserve = 136, Rpm = 330, Auto = false, Damage = 26, Range = 95, Spread = 0.006f, Recoil = 0.022f, Reload = 1.25f, Tint = new Color(0.25f, 0.26f, 0.28f), Muzzle = new Vector3(0, 0.024f, -0.215f) },
        new() { Id = "mp5", Name = "MP5", Mag = 30, Reserve = 240, Rpm = 800, Auto = true, Damage = 18, Range = 130, Spread = 0.014f, Recoil = 0.007f, Reload = 1.75f, Tint = new Color(0.14f, 0.14f, 0.15f), Muzzle = new Vector3(0, 0.012f, -0.345f) },
        new() { Id = "bmg", Name = "50 BMG", Mag = 10, Reserve = 30, Rpm = 55, Auto = false, Damage = 170, Range = 520, Spread = 0.0016f, Recoil = 0.075f, Reload = 2.9f, Tint = new Color(0.33f, 0.30f, 0.25f), Muzzle = new Vector3(0, 0.014f, -0.685f) },
        new() { Id = "tec9", Name = "TEC-9", Mag = 32, Reserve = 256, Rpm = 900, Auto = true, Damage = 16, Range = 90, Spread = 0.03f, Recoil = 0.008f, Reload = 1.5f, Tint = new Color(0.18f, 0.18f, 0.2f), Muzzle = new Vector3(0, 0.012f, -0.310f) },
        new() { Id = "ak47", Name = "AK-47", Mag = 30, Reserve = 240, Rpm = 600, Auto = true, Damage = 36, Range = 300, Spread = 0.012f, Recoil = 0.019f, Reload = 2.1f, Tint = new Color(0.42f, 0.26f, 0.12f), Muzzle = new Vector3(0, 0.020f, -0.505f) },
    };

    private readonly int[] _mag = new int[5];
    private readonly int[] _reserve = new int[5];
    private int _current;
    private Node3D _holder;
    private Node3D _modelRoot;
    private OmniLight3D _flash;
    private MeshInstance3D _flashMesh;
    private AudioStreamPlayer3D _shot;
    private Camera3D _cam;
    private PedestrianSystem _peds;
    private Hud _hud;
    private SfxSystem _sfx;
    private Node3D _world;
    private float _cooldown, _reloadT, _flashT, _time;
    private bool _prevFire;
    public bool Enabled;
    public float Recoil;
    public Def Current => Defs[_current];
    public bool Reloading => _reloadT > 0;

    public void Init(Camera3D cam, PedestrianSystem peds, Hud hud, SfxSystem sfx, Node3D world)
    {
        _cam = cam; _peds = peds; _hud = hud; _sfx = sfx; _world = world;
        for (int i = 0; i < Defs.Length; i++) { _mag[i] = Defs[i].Mag; _reserve[i] = Defs[i].Reserve; }

        _holder = new Node3D { Name = "Zbraň", Position = new Vector3(0.26f, -0.22f, -0.48f) };
        cam.AddChild(_holder);
        _modelRoot = new Node3D();
        _holder.AddChild(_modelRoot);
        _flash = new OmniLight3D
        {
            Position = new Vector3(0.05f, 0.03f, -0.55f),
            LightColor = new Color(1f, 0.85f, 0.45f),
            LightEnergy = 0,
            OmniRange = 9f,
        };
        _holder.AddChild(_flash);
        // úsťový záblesk: billboard kvad s procedurálnym gradientom (svetlo je
        // samostatné — kvad dá blesku tvar, lampa osvieti stenu)
        _flashMesh = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(0.18f, 0.18f) },
            Position = _flash.Position,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
            MaterialOverride = FlashMaterial(),
        };
        _holder.AddChild(_flashMesh);
        // výstrel: procedurálna vlna (krátky praskot + hlboký chvost), lebo v
        // godot/Audio/ žiadny gunshot neexistuje a monolit ho nedodá
        _shot = new AudioStreamPlayer3D
        {
            Stream = BuildGunshot(),
            VolumeDb = 4f,
            UnitSize = 10f,
            MaxDistance = 90f,
        };
        _holder.AddChild(_shot);
        Select(0);
        SetEnabled(false);
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        _holder.Visible = on;
        _hud?.SetCrosshair(on);
        if (!on) _hud?.SetWeapon("", 0, 0);
        else UpdateHud();
    }

    public void Select(int i)
    {
        if (i < 0 || i >= Defs.Length) return;
        _current = i;
        _reloadT = 0;
        RebuildModel();
        // záblesk aj zvuk sedia vždy na ústi práve vybratej zbrane
        _flash.Position = Current.Muzzle;
        _flashMesh.Position = Current.Muzzle;
        _shot.Position = Current.Muzzle;
        UpdateHud();
    }

    // ---------- MODELY ZBRANÍ ----------
    // Smer hlavne = −Z. Každá zbraň má vlastnú siluetu: záver, rám, rukoväť,
    // lučík, zásobník, mieridlá. Predtým to boli tri krabice pre všetkých päť.
    private void RebuildModel()
    {
        foreach (Node c in _modelRoot.GetChildren()) c.QueueFree();
        var w = Current;
        // kov bez odrazov environmentu je v Godote čierny — svetlý albedo +
        // špeculár a jemný emisiálny nádich udržia zbraň čitateľnú v tieni
        var metal = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            AlbedoColor = w.Tint.Lightened(0.30f),
            Metallic = 0.8f,
            Roughness = 0.30f,
            MetallicSpecular = 0.70f,
            EmissionEnabled = true,
            Emission = new Color(0.05f, 0.06f, 0.08f),
            EmissionEnergyMultiplier = 0.5f,
        };
        var polymer = new StandardMaterial3D { VertexColorUseAsAlbedo = true, AlbedoColor = new Color(0.10f, 0.105f, 0.115f), Roughness = 0.58f, Metallic = 0.10f };
        var wood = new StandardMaterial3D { VertexColorUseAsAlbedo = true, AlbedoColor = new Color(0.30f, 0.14f, 0.055f), Roughness = 0.55f };
        var steel = new StandardMaterial3D { VertexColorUseAsAlbedo = true, AlbedoColor = new Color(0.42f, 0.44f, 0.48f), Metallic = 0.85f, Roughness = 0.22f, MetallicSpecular = 0.65f };

        var gm = new Geo();
        var gp = new Geo();
        var gw = new Geo();
        var gs = new Geo();
        switch (_current)
        {
            case 0: BuildPistol(gm, gp, gs); break;
            case 1: BuildMp5(gm, gp, gs); break;
            case 2: BuildSniper(gm, gp, gw, gs); break;
            case 3: BuildTec9(gm, gp, gs); break;
            default: BuildAk(gm, gp, gw, gs); break;
        }

        var mesh = MeshKit.Commit(new (Geo, Material)[]
        {
            (gm, metal), (gp, polymer), (gw, wood), (gs, steel),
        });
        _modelRoot.AddChild(new MeshInstance3D
        {
            Name = "Model" + w.Id,
            Mesh = mesh,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    private static readonly Color W = Colors.White;

    // ---------- ÚSTOVÝ ZÁBLESK + ZVUK VÝSTRELU ----------
    /// <summary>Materiál záblesku: neosvetlený billboard s aditívnym blendom
    /// a radiálnym gradientom (bielo-žlté jadro → oranžový okraj).</summary>
    private static StandardMaterial3D FlashMaterial()
    {
        const int s = 64;
        var img = Image.CreateEmpty(s, s, false, Image.Format.Rgba8);
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float r = new Vector2(x + 0.5f - s / 2, y + 0.5f - s / 2).Length() / (s * 0.5f);
                float a = Mathf.Clamp(1f - r, 0f, 1f);
                img.SetPixel(x, y, new Color(1f, 0.85f - 0.35f * r, 0.45f * (1f - r) + 0.05f, a * a));
            }
        return new StandardMaterial3D
        {
            AlbedoTexture = ImageTexture.CreateFromImage(img),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            DisableReceiveShadows = true,
        };
    }

    /// <summary>
    /// Procedurálny výstrel: ~30 ms biely šum s prudkým exponenciálnym
    /// útlmom (praskot) + ~200 ms hlboký chvost (filtrovaný šum + tón).
    /// 44 100 Hz, 16-bit mono. Generovaný raz pri štarte, pretože v
    /// godot/Audio/ žiadny výstrel nie je.
    /// </summary>
    private static AudioStreamWav BuildGunshot()
    {
        const int rate = 44100;
        const float dur = 0.32f;
        int n = (int)(rate * dur);
        var data = new byte[n * 2];
        var rng = new RandomNumberGenerator { Seed = 20261008 };
        float lp = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)rate;
            float noise = rng.RandfRange(-1f, 1f);
            lp += 0.18f * (noise - lp);   // jednopólový dolnopriepust na chvost
            float crack = t < 0.03f ? noise * Mathf.Exp(-t / 0.006f) : 0f;
            float tail = lp * 1.6f * Mathf.Exp(-t / 0.07f) * (t < 0.22f ? 1f : Mathf.Max(0f, 1f - (t - 0.22f) / 0.10f));
            float thump = 0.55f * Mathf.Sin(Mathf.Tau * 95f * t) * Mathf.Exp(-t / 0.07f);
            float smp = Mathf.Clamp(crack * 0.9f + tail * 0.5f + thump, -1f, 1f);
            short v = (short)(smp * 32760f);
            data[i * 2] = (byte)(v & 0xFF);
            data[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = rate,
            Stereo = false,
            Data = data,
        };
    }

    private static void Grip(Geo g, Vector3 center, Vector3 size, float tilt, float bevel = 0.3f)
    {
        var t = new Geo();
        t.RoundedBox(Vector3.Zero, size, W, bevel);
        g.AppendTransformed(t, new Transform3D(new Basis(Vector3.Right, tilt), center));
    }

    private static void Loop(Geo g, float r, params Vector3[] pts)
    {
        for (int i = 0; i < pts.Length - 1; i++) g.Tube(pts[i], pts[i + 1], r, r, W, 6);
    }

    private static void BuildPistol(Geo m, Geo p, Geo s)
    {
        var dark = new Color(0.55f, 0.55f, 0.58f);
        var white = new Color(1.6f, 1.6f, 1.5f);   // bodky mieridiel (HDR nad lakom)
        // ---------- záver (slide) ----------
        m.RoundedBox(new Vector3(0, 0.024f, -0.080f), new Vector3(0.030f, 0.036f, 0.210f), W, 0.30f);
        // výmetný port na pravej strane + zadná doska záveru
        m.RoundedBox(new Vector3(0.012f, 0.030f, -0.065f), new Vector3(0.008f, 0.014f, 0.055f), dark, 0.4f);
        m.RoundedBox(new Vector3(0, 0.024f, 0.026f), new Vector3(0.026f, 0.030f, 0.008f), dark, 0.4f);
        // rebrovanie záveru (predné a zadné peny na uchopenie)
        for (int i = 0; i < 4; i++)
            m.RoundedBox(new Vector3(0, 0.024f, 0.014f + i * 0.011f), new Vector3(0.032f, 0.024f, 0.004f), dark, 0.3f);
        for (int i = 0; i < 3; i++)
            m.RoundedBox(new Vector3(0, 0.024f, -0.148f - i * 0.011f), new Vector3(0.032f, 0.024f, 0.004f), dark, 0.3f);
        // kohútik vzadu
        m.Tube(new Vector3(0, 0.018f, 0.030f), new Vector3(0, 0.032f, 0.040f), 0.006f, 0.004f, W, 6);
        // ---------- hlaveň v ústí ----------
        s.Tube(new Vector3(0, 0.024f, -0.180f), new Vector3(0, 0.024f, -0.212f), 0.0105f, 0.0095f, W, 10);
        // ---------- rám + rukoväť ----------
        p.RoundedBox(new Vector3(0, -0.002f, -0.045f), new Vector3(0.028f, 0.028f, 0.150f), W, 0.3f);
        Grip(p, new Vector3(0, -0.062f, 0.016f), new Vector3(0.030f, 0.108f, 0.044f), -0.30f);
        // panely rukoväti (jemný stipple dotyk, o odtieň svetlejšie)
        var panel = new Color(0.62f, 0.62f, 0.65f);
        for (int side = -1; side <= 1; side += 2)
            p.RoundedBox(new Vector3(side * 0.0158f, -0.064f, 0.014f), new Vector3(0.002f, 0.070f, 0.032f), panel, 0.4f);
        // zásobník mierne vyčnievajúci + základná doska
        s.RoundedBox(new Vector3(0, -0.107f, 0.024f), new Vector3(0.024f, 0.014f, 0.038f), W, 0.3f);
        p.RoundedBox(new Vector3(0, -0.116f, 0.033f), new Vector3(0.031f, 0.010f, 0.048f), W, 0.25f);
        // tlačidlo vypúšťania zásobníka
        p.RoundedBox(new Vector3(0.015f, -0.012f, 0.012f), new Vector3(0.004f, 0.010f, 0.010f), panel, 0.4f);
        // ---------- spúšť + lučík ----------
        Loop(p, 0.005f, new Vector3(0, -0.020f, -0.030f), new Vector3(0, -0.056f, -0.014f),
             new Vector3(0, -0.052f, 0.020f), new Vector3(0, -0.010f, 0.028f));
        p.Tube(new Vector3(0, -0.024f, -0.026f), new Vector3(0, -0.044f, -0.020f), 0.0035f, 0.003f, W, 6);
        // ---------- mieridlá: muška s bodkou + zamíračka s zárezom ----------
        m.RoundedBox(new Vector3(0, 0.047f, -0.158f), new Vector3(0.006f, 0.010f, 0.007f), W, 0.2f);
        m.RoundedBox(new Vector3(0, 0.051f, -0.159f), new Vector3(0.0035f, 0.003f, 0.004f), white, 0.3f);
        m.RoundedBox(new Vector3(-0.009f, 0.047f, 0.020f), new Vector3(0.006f, 0.010f, 0.008f), W, 0.2f);
        m.RoundedBox(new Vector3(0.009f, 0.047f, 0.020f), new Vector3(0.006f, 0.010f, 0.008f), W, 0.2f);
        m.RoundedBox(new Vector3(0, 0.051f, 0.020f), new Vector3(0.006f, 0.003f, 0.004f), white, 0.3f);
    }

    private static void BuildMp5(Geo m, Geo p, Geo s)
    {
        p.RoundedBox(new Vector3(0, 0.010f, -0.095f), new Vector3(0.040f, 0.062f, 0.250f), W, 0.22f);
        m.RoundedBox(new Vector3(0, 0.012f, -0.235f), new Vector3(0.034f, 0.040f, 0.090f), W, 0.3f);
        s.Tube(new Vector3(0, 0.012f, -0.270f), new Vector3(0, 0.012f, -0.330f), 0.010f, 0.009f, W, 10);
        s.Tube(new Vector3(0, 0.012f, -0.330f), new Vector3(0, 0.012f, -0.342f), 0.014f, 0.013f, W, 8);
        // predpažbie + rukoväť + pažba
        p.RoundedBox(new Vector3(0, -0.026f, -0.205f), new Vector3(0.030f, 0.052f, 0.060f), W, 0.35f);
        Grip(p, new Vector3(0, -0.055f, 0.020f), new Vector3(0.030f, 0.095f, 0.040f), -0.28f);
        p.RoundedBox(new Vector3(0, 0.012f, 0.095f), new Vector3(0.022f, 0.042f, 0.120f), W, 0.3f);
        p.RoundedBox(new Vector3(0, 0.010f, 0.158f), new Vector3(0.026f, 0.060f, 0.020f), W, 0.2f);
        // zakrivený zásobník
        p.Tube(new Vector3(0, -0.024f, -0.045f), new Vector3(0, -0.115f, -0.022f), 0.020f, 0.019f, W, 8);
        p.Tube(new Vector3(0, -0.115f, -0.022f), new Vector3(0, -0.150f, -0.040f), 0.019f, 0.017f, W, 8);
        Loop(p, 0.005f, new Vector3(0, -0.020f, -0.045f), new Vector3(0, -0.055f, -0.028f), new Vector3(0, -0.050f, 0.008f));
        // mieridlá
        m.RoundedBox(new Vector3(0, 0.045f, 0.010f), new Vector3(0.028f, 0.012f, 0.010f), W, 0.2f);
        m.RoundedBox(new Vector3(0, 0.045f, -0.255f), new Vector3(0.008f, 0.014f, 0.008f), W, 0.2f);
    }

    private static void BuildTec9(Geo m, Geo p, Geo s)
    {
        p.RoundedBox(new Vector3(0, 0.002f, -0.090f), new Vector3(0.040f, 0.058f, 0.235f), W, 0.18f);
        m.Tube(new Vector3(0, 0.012f, -0.200f), new Vector3(0, 0.012f, -0.285f), 0.019f, 0.019f, W, 12);
        s.Tube(new Vector3(0, 0.012f, -0.285f), new Vector3(0, 0.012f, -0.305f), 0.009f, 0.008f, W, 8);
        // chladiaca štrbina
        m.RoundedBox(new Vector3(0, 0.012f, -0.240f), new Vector3(0.041f, 0.030f, 0.070f), W, 0.28f);
        Grip(p, new Vector3(0, -0.062f, 0.020f), new Vector3(0.032f, 0.115f, 0.042f), -0.22f);
        p.RoundedBox(new Vector3(0, -0.130f, 0.020f), new Vector3(0.036f, 0.020f, 0.052f), W, 0.25f);
        Loop(p, 0.005f, new Vector3(0, -0.018f, -0.040f), new Vector3(0, -0.058f, -0.020f), new Vector3(0, -0.052f, 0.012f));
        m.RoundedBox(new Vector3(0, 0.036f, 0.000f), new Vector3(0.026f, 0.010f, 0.010f), W, 0.2f);
        m.RoundedBox(new Vector3(0, 0.036f, -0.195f), new Vector3(0.007f, 0.012f, 0.007f), W, 0.2f);
    }

    private static void BuildAk(Geo m, Geo p, Geo wood, Geo s)
    {
        // prijímač + kryt
        m.RoundedBox(new Vector3(0, 0.008f, -0.095f), new Vector3(0.046f, 0.062f, 0.245f), W, 0.25f);
        m.RoundedBox(new Vector3(0, 0.035f, -0.085f), new Vector3(0.040f, 0.030f, 0.230f), W, 0.4f);
        // drevené predpažbie + pažba + rukoväť
        wood.RoundedBox(new Vector3(0, 0.016f, -0.238f), new Vector3(0.046f, 0.052f, 0.150f), W, 0.3f);
        wood.RoundedBox(new Vector3(0, 0.000f, 0.140f), new Vector3(0.036f, 0.062f, 0.230f), W, 0.3f);
        Grip(wood, new Vector3(0, -0.058f, 0.010f), new Vector3(0.032f, 0.090f, 0.040f), -0.35f);
        // hlaveň, plyn, úsťová brzda
        s.Tube(new Vector3(0, 0.020f, -0.300f), new Vector3(0, 0.020f, -0.470f), 0.010f, 0.009f, W, 10);
        s.Tube(new Vector3(0, 0.048f, -0.180f), new Vector3(0, 0.048f, -0.300f), 0.011f, 0.010f, W, 8);
        m.RoundedBox(new Vector3(0, 0.020f, -0.485f), new Vector3(0.036f, 0.032f, 0.070f), W, 0.3f);
        // zakrivený kovový zásobník (tri segmenty)
        s.Tube(new Vector3(0, -0.030f, -0.130f), new Vector3(0, -0.100f, -0.105f), 0.020f, 0.021f, W, 8);
        s.Tube(new Vector3(0, -0.100f, -0.105f), new Vector3(0, -0.165f, -0.052f), 0.021f, 0.020f, W, 8);
        s.Tube(new Vector3(0, -0.165f, -0.052f), new Vector3(0, -0.205f, 0.020f), 0.020f, 0.018f, W, 8);
        // lučík
        Loop(p, 0.005f, new Vector3(0, -0.020f, -0.065f), new Vector3(0, -0.058f, -0.045f), new Vector3(0, -0.050f, 0.005f));
        // mieridlá a poistka
        m.RoundedBox(new Vector3(0, 0.056f, 0.005f), new Vector3(0.026f, 0.012f, 0.010f), W, 0.2f);
        m.RoundedBox(new Vector3(0, 0.062f, -0.300f), new Vector3(0.007f, 0.020f, 0.007f), W, 0.2f);
        m.RoundedBox(new Vector3(0.026f, 0.020f, -0.020f), new Vector3(0.006f, 0.030f, 0.070f), W, 0.25f);
    }

    private static void BuildSniper(Geo m, Geo p, Geo wood, Geo s)
    {
        // dlhá hlaveň + mohutná úsťová brzda
        s.Tube(new Vector3(0, 0.014f, -0.240f), new Vector3(0, 0.014f, -0.620f), 0.013f, 0.011f, W, 12);
        m.RoundedBox(new Vector3(0, 0.014f, -0.660f), new Vector3(0.048f, 0.046f, 0.090f), W, 0.3f);
        // telo + komora
        m.RoundedBox(new Vector3(0, 0.006f, -0.115f), new Vector3(0.052f, 0.070f, 0.300f), W, 0.22f);
        m.RoundedBox(new Vector3(0, 0.046f, -0.150f), new Vector3(0.046f, 0.024f, 0.190f), W, 0.4f);
        // puškohľad
        s.Tube(new Vector3(0, 0.092f, -0.040f), new Vector3(0, 0.092f, -0.310f), 0.030f, 0.028f, W, 14);
        m.Tube(new Vector3(0, 0.092f, -0.310f), new Vector3(0, 0.092f, -0.335f), 0.032f, 0.033f, W, 12);
        m.RoundedBox(new Vector3(0, 0.062f, -0.070f), new Vector3(0.024f, 0.040f, 0.024f), W, 0.3f);
        m.RoundedBox(new Vector3(0, 0.062f, -0.250f), new Vector3(0.024f, 0.040f, 0.024f), W, 0.3f);
        // pažba + lícnica + rukoväť
        wood.RoundedBox(new Vector3(0, -0.004f, 0.150f), new Vector3(0.050f, 0.100f, 0.250f), W, 0.25f);
        wood.RoundedBox(new Vector3(0, 0.045f, 0.060f), new Vector3(0.044f, 0.036f, 0.090f), W, 0.35f);
        Grip(p, new Vector3(0, -0.062f, 0.010f), new Vector3(0.034f, 0.100f, 0.044f), -0.30f);
        // zásobník + dvojnožka
        m.RoundedBox(new Vector3(0, -0.062f, -0.120f), new Vector3(0.044f, 0.070f, 0.090f), W, 0.25f);
        s.Tube(new Vector3(-0.016f, -0.020f, -0.250f), new Vector3(-0.110f, -0.150f, -0.320f), 0.007f, 0.006f, W, 6);
        s.Tube(new Vector3(0.016f, -0.020f, -0.250f), new Vector3(0.110f, -0.150f, -0.320f), 0.007f, 0.006f, W, 6);
        // bolt
        m.Tube(new Vector3(0.026f, 0.020f, -0.080f), new Vector3(0.070f, 0.010f, -0.060f), 0.008f, 0.007f, W, 6);
        m.Ellipsoid(new Vector3(0.072f, 0.008f, -0.058f), new Vector3(0.014f, 0.014f, 0.014f), W, 6, 8);
    }

    public void Update(float dt, bool inputAllowed)
    {
        _time += dt;
        _cooldown -= dt;
        Recoil = Mathf.MoveToward(Recoil, 0, dt * 0.22f);
        if (_flashT > 0)
        {
            _flashT -= dt;
            float k = Mathf.Max(0f, _flashT) / 0.05f;
            _flash.LightEnergy = k * 28f;
            _flashMesh.Scale = Vector3.One * (0.7f + 0.6f * k);
        }
        else
        {
            _flash.LightEnergy = 0;
            _flashMesh.Visible = false;
        }

        if (_reloadT > 0)
        {
            _reloadT -= dt;
            if (_reloadT <= 0)
            {
                int need = Current.Mag - _mag[_current];
                int give = Mathf.Min(need, _reserve[_current]);
                _mag[_current] += give;
                _reserve[_current] -= give;
                UpdateHud();
            }
        }

        if (!Enabled) return;
        // jemné kývanie zbrane
        _holder.Position = new Vector3(
            0.26f + Mathf.Sin(_time * 2.2f) * 0.006f,
            -0.22f + Mathf.Abs(Mathf.Sin(_time * 4.4f)) * 0.008f,
            -0.48f + Recoil * 0.6f);
        _holder.Rotation = new Vector3(Recoil * 2.2f, 0, 0);

        if (!inputAllowed) { _prevFire = false; return; }

        bool fire = Input.IsMouseButtonPressed(MouseButton.Left);
        bool pressed = fire && !_prevFire;
        _prevFire = fire;

        if (Input.IsActionPressed(GameInput.Reload)) Reload();
        for (int i = 0; i < Defs.Length; i++)
            if (Input.IsActionPressed((StringName)$"weapon_{i + 1}")) Select(i);

        var w = Current;
        if ((w.Auto && fire) || (!w.Auto && pressed)) Fire();
    }

    public void Reload()
    {
        if (_reloadT > 0 || _mag[_current] >= Current.Mag || _reserve[_current] <= 0) return;
        _reloadT = Current.Reload;
        _sfx?.Reload();
        UpdateHud();
    }

    /// <summary>Diagnostický výstrel (headless test / screenshot bez myši).</summary>
    public void DebugFire() => Fire();

    private void Fire()
    {
        if (_cooldown > 0 || _reloadT > 0) return;
        var w = Current;
        if (_mag[_current] <= 0) { Reload(); return; }
        _mag[_current]--;
        _cooldown = 60f / w.Rpm;
        Recoil = Mathf.Min(0.12f, Recoil + w.Recoil);
        _flashT = 0.05f;

        Vector3 origin = _cam.GlobalPosition;
        Basis basis = _cam.GlobalTransform.Basis;
        Vector3 dir = -basis.Z;
        var rng = new RandomNumberGenerator { Seed = (ulong)Time.GetTicksUsec() };
        dir = (dir + basis.X * rng.RandfRange(-w.Spread, w.Spread) + basis.Y * rng.RandfRange(-w.Spread, w.Spread)).Normalized();

        // úsťový záblesk + výstrel z ústia (skutočný 3D páchol, nie pípanie)
        _flashMesh.Visible = true;
        _flashMesh.Scale = Vector3.One * rng.RandfRange(0.8f, 1.35f);
        _shot.PitchScale = 0.92f + rng.RandfRange(-0.06f, 0.08f);
        _shot.Play();

        Vector3 end = origin + dir * w.Range;
        if (_peds != null && _peds.Active && _peds.Raycast(origin, dir, w.Range, out Vector3 hit, out int idx))
        {
            _peds.Hit(idx);
            end = hit;
        }
        Tracer(origin + basis.X * 0.15f - basis.Y * 0.1f - basis.Z * 0.3f, end);
        if (_peds != null) _peds.Flee(new Vector2(origin.X, origin.Z));
        UpdateHud();
    }

    private void Tracer(Vector3 from, Vector3 to)
    {
        float len = from.DistanceTo(to);
        if (len < 0.1f) return;
        var mat = new StandardMaterial3D
        {
            AlbedoColor = new Color(1f, 0.82f, 0.35f),
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        var mi = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.025f, 0.025f, len) },
            MaterialOverride = mat,
        };
        _world.AddChild(mi);
        mi.GlobalPosition = from;
        mi.LookAt(to, Vector3.Up);
        mi.Position += mi.GlobalTransform.Basis.Z * (len * 0.5f) * -1f;
        GetTree().CreateTimer(0.05).Timeout += mi.QueueFree;
    }

    private void UpdateHud() => _hud?.SetWeapon(Current.Name, _mag[_current], _reserve[_current]);
}
