using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Kĺbová postava pre cutscény (JÁ = hráč, Peter). Hlava, trup, ramená,
/// lakte, boky a kolená sú samostatné uzly, takže AnimationPlayer môže
/// hýbať každým kĺbom zvlášť: IdleBreathe, Walk, TalkGesture, PanicSit
/// (v aute) a SmokeChill (opretý o kapotu). Rozmery sedia s PedModel
/// (1,78 m, ramená ±0,205 m / 1,405 m). Scéna PlayerCharacter.tscn /
/// PeterCharacter.tscn nesie len tento skript + AnimationPlayer; telo
/// sa stavia v kóde (ako zvyšok projektu — žiadne zakódované meshe).
/// </summary>
public partial class CharacterRig : Node3D
{
    [Export] public bool IsPeter;

    private Node3D _body, _torso, _head;
    private Node3D _shoulderL, _shoulderR, _elbowL, _elbowR, _hipL, _hipR, _kneeL, _kneeR;
    private AnimationPlayer _ap;
    private bool _built;

    public static readonly string[] AnimNames = { "IdleBreathe", "Walk", "TalkGesture", "PanicSit", "SmokeChill" };

    public string CurrentAnim { get; private set; } = "";

    public override void _Ready()
    {
        BuildBody();
    }

    public bool HasAnim(string name)
    {
        BuildBody();
        return _ap != null && _ap.HasAnimation(name);
    }

    public void PlayAnim(string name, float speed = 1f)
    {
        BuildBody();
        if (_ap == null || !_ap.HasAnimation(name)) return;
        _ap.Play(name, 0.12f, speed);
        CurrentAnim = name;
    }

    /// <summary>Postaví kĺbovú kostru + meshe (idempotentné).</summary>
    public void BuildBody()
    {
        if (_built) return;
        _built = true;

        var torsoCol = IsPeter ? new Color(1f, 0.46f, 0.03f) : new Color(0.16f, 0.20f, 0.34f); // Peter: vesta, JÁ: mikina
        var sleeveCol = IsPeter ? torsoCol : torsoCol.Darkened(0.08f);
        var skin = IsPeter ? PedModel.Skin : PedModel.SkinDark.Lerp(PedModel.Skin, 0.4f);
        var shoeCol = IsPeter ? PedModel.Shoe : new Color(0.82f, 0.82f, 0.84f);
        var hairCol = IsPeter ? PedModel.Hair : new Color(0.22f, 0.13f, 0.07f);

        _ap = GetNodeOrNull<AnimationPlayer>("AnimationPlayer");
        if (_ap == null)
        {
            _ap = new AnimationPlayer { Name = "AnimationPlayer" };
            AddChild(_ap);
        }

        var mat = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            Roughness = 0.82f,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        };

        _body = new Node3D { Name = "Body" };
        AddChild(_body);

        // panva (rifle) sedí priamo v tele, trup sa nakláňa nad ňou
        var pelvis = new Geo();
        pelvis.LoftY(new[]
        {
            (0.84f, 0.150f, 0.100f), (0.94f, 0.163f, 0.107f), (1.02f, 0.156f, 0.103f),
        }, PedModel.Pants, 14, 0.82f);
        AddMesh(_body, pelvis, mat, Vector3.Zero);

        // ---------- trup (kĺb v bokoch, 0,95 m) ----------
        _torso = new Node3D { Name = "TorsoPivot", Position = new Vector3(0, 0.95f, 0) };
        _body.AddChild(_torso);
        var torso = new Geo();
        torso.LoftY(new[]
        {
            (0.00f, 0.152f, 0.101f), (0.11f, 0.150f, 0.099f), (0.21f, 0.164f, 0.108f),
            (0.32f, 0.188f, 0.120f), (0.41f, 0.202f, 0.126f), (0.465f, 0.196f, 0.118f),
            (0.495f, 0.110f, 0.086f),
        }, torsoCol, 18, 0.80f);
        if (!IsPeter)
        {
            // zips + vrecko mikiny + kapucňa za krkom
            var dark = torsoCol.Darkened(0.35f);
            torso.Tube(new Vector3(0, 0.10f, 0.118f), new Vector3(0, 0.44f, 0.126f), 0.010f, 0.010f, dark, 6, caps: false);
            torso.RoundedBox(new Vector3(0, 0.13f, 0.105f), new Vector3(0.20f, 0.09f, 0.045f), dark, 0.3f);
            torso.Ellipsoid(new Vector3(0, 0.47f, -0.085f), new Vector3(0.105f, 0.075f, 0.055f), torsoCol.Darkened(0.12f), 8, 12, 0.9f, 0.15f);
        }
        else
        {
            // reflexný pruh vesty
            torso.Tube(new Vector3(-0.16f, 0.30f, 0.118f), new Vector3(0.16f, 0.30f, 0.118f), 0.016f, 0.016f,
                new Color(0.85f, 0.88f, 0.90f), 6, caps: false);
        }
        AddMesh(_torso, torso, mat, Vector3.Zero);

        // ---------- hlava (kĺb v krku, 1,45 m) ----------
        _head = new Node3D { Name = "HeadPivot", Position = new Vector3(0, 0.50f, 0) };
        _torso.AddChild(_head);
        var head = new Geo();
        BuildHead(head, skin, hairCol, IsPeter);
        AddMesh(_head, head, mat, Vector3.Zero);

        // ---------- ruky: rameno -> lakeť -> predlaktie + dlaň ----------
        (_shoulderL, _elbowL) = BuildArm(_torso, -1, sleeveCol, skin, mat, "ShoulderL", "ElbowL");
        (_shoulderR, _elbowR) = BuildArm(_torso, 1, sleeveCol, skin, mat, "ShoulderR", "ElbowR");

        // ---------- nohy: bok -> koleno -> lýtko + topánka ----------
        (_hipL, _kneeL) = BuildLeg(_body, -1, shoeCol, mat, "HipL", "KneeL");
        (_hipR, _kneeR) = BuildLeg(_body, 1, shoeCol, mat, "HipR", "KneeR");

        BuildAnimations();
    }

    private void BuildHead(Geo g, Color skin, Color hairCol, bool cap)
    {
        // súradnice relatívne ku HeadPivot (absolútne − 1,45 m)
        g.Tube(new Vector3(0, -0.06f, 0), new Vector3(0, 0.07f, 0.004f), 0.058f, 0.052f, skin.Darkened(0.1f), 10, caps: false);
        g.Ellipsoid(new Vector3(0, 0.175f, 0.006f), new Vector3(0.088f, 0.115f, 0.096f), skin, 12, 16, 0.92f, 0.16f);
        g.Ellipsoid(new Vector3(0, 0.135f, 0.022f), new Vector3(0.066f, 0.055f, 0.078f), skin, 8, 12, 0.9f, 0.1f);
        foreach (int s in new[] { -1, 1 })
        {
            g.Ellipsoid(new Vector3(s * 0.087f, 0.182f, 0.002f), new Vector3(0.016f, 0.032f, 0.022f), skin.Darkened(0.08f), 6, 8, 1f, 0.1f);
            g.Ellipsoid(new Vector3(s * 0.034f, 0.198f, 0.084f), new Vector3(0.012f, 0.011f, 0.010f), PedModel.Eye, 4, 6, 1f, 0f);
            g.Ellipsoid(new Vector3(s * 0.034f, 0.221f, 0.082f), new Vector3(0.021f, 0.005f, 0.008f), hairCol, 3, 5, 1f, 0f);
        }
        g.Ellipsoid(new Vector3(0, 0.172f, 0.095f), new Vector3(0.017f, 0.026f, 0.020f), skin, 5, 7, 1f, 0.05f);
        // vlasy
        g.Ellipsoid(new Vector3(0, 0.238f, -0.012f), new Vector3(0.092f, 0.070f, 0.100f), hairCol, 9, 14, 0.88f, 0.14f, 0.03f, 1.3f);
        g.Ellipsoid(new Vector3(0, 0.165f, -0.052f), new Vector3(0.086f, 0.075f, 0.060f), hairCol, 8, 12, 0.9f, 0.12f);
        if (cap)
        {
            var capCol = new Color(1f, 0.62f, 0.04f);
            g.Ellipsoid(new Vector3(0, 0.244f, -0.006f), new Vector3(0.096f, 0.072f, 0.100f), capCol, 8, 14, 0.9f, 0.12f);
            g.RoundedBox(new Vector3(0, 0.222f, 0.108f), new Vector3(0.150f, 0.020f, 0.105f), capCol.Darkened(0.12f), 0.3f);
        }
    }

    private (Node3D Shoulder, Node3D Elbow) BuildArm(Node3D parent, int side, Color sleeve, Color skin, Material mat, string shoulderName, string elbowName)
    {
        float sx = side;
        var shoulder = new Node3D
        {
            Name = shoulderName,
            Position = new Vector3(sx * PedModel.ShoulderX, PedModel.ShoulderY - 0.95f, 0),
        };
        parent.AddChild(shoulder);
        Vector3 elbowLocal = new(sx * 0.050f, -0.295f, 0.012f);
        var upper = new Geo();
        upper.Tube(new Vector3(sx * 0.006f, 0.010f, 0), elbowLocal, 0.062f, 0.048f, sleeve, 10, caps: false);
        upper.Tube(elbowLocal, elbowLocal + new Vector3(sx * 0.004f, -0.060f, 0.002f), 0.048f, 0.045f, sleeve, 10, caps: false);
        AddMesh(shoulder, upper, mat, Vector3.Zero);

        var elbow = new Node3D { Name = elbowName, Position = elbowLocal };
        shoulder.AddChild(elbow);
        var fore = new Geo();
        Vector3 wristLocal = new(sx * 0.018f, -0.240f, 0.018f);
        fore.Tube(new Vector3(sx * 0.004f, -0.055f, 0.002f), wristLocal, 0.044f, 0.033f, skin, 9, caps: false);
        fore.Ellipsoid(wristLocal + new Vector3(sx * 0.004f, -0.052f, 0.004f),
            new Vector3(0.036f, 0.058f, 0.030f), skin, 7, 10, 0.95f, 0.15f);
        AddMesh(elbow, fore, mat, Vector3.Zero);
        return (shoulder, elbow);
    }

    private (Node3D Hip, Node3D Knee) BuildLeg(Node3D parent, int side, Color shoeCol, Material mat, string hipName, string kneeName)
    {
        float sx = side;
        var hip = new Node3D { Name = hipName, Position = new Vector3(sx * 0.088f, 0.95f, 0) };
        parent.AddChild(hip);
        var thigh = new Geo();
        thigh.Tube(new Vector3(0, -0.02f, 0), new Vector3(sx * 0.010f, -0.42f, 0.002f), 0.088f, 0.062f, PedModel.Pants, 10, caps: false);
        AddMesh(hip, thigh, mat, Vector3.Zero);

        var knee = new Node3D { Name = kneeName, Position = new Vector3(sx * 0.010f, -0.45f, 0.002f) };
        hip.AddChild(knee);
        var calf = new Geo();
        calf.Tube(new Vector3(0, -0.06f, 0), new Vector3(sx * 0.004f, -0.40f, 0.010f), 0.066f, 0.044f, PedModel.Pants, 10, caps: false);
        calf.RoundedBox(new Vector3(sx * 0.002f, -0.445f, 0.055f), new Vector3(0.115f, 0.11f, 0.29f), shoeCol, 0.34f);
        AddMesh(knee, calf, mat, Vector3.Zero);
        return (hip, knee);
    }

    private static void AddMesh(Node3D parent, Geo geo, Material mat, Vector3 pos)
    {
        parent.AddChild(new MeshInstance3D
        {
            Mesh = MeshKit.Commit(new[] { (geo, mat) }),
            Position = pos,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
        });
    }

    // ---------- procedurálne animácie (AnimationPlayer knižnica) ----------

    private void BuildAnimations()
    {
        var lib = new AnimationLibrary();
        lib.AddAnimation("IdleBreathe", Idle());
        lib.AddAnimation("Walk", Walk());
        lib.AddAnimation("TalkGesture", Talk());
        lib.AddAnimation("PanicSit", Panic());
        lib.AddAnimation("SmokeChill", Smoke());
        _ap.AddAnimationLibrary("", lib);
    }

    private static void Track(Animation a, string path, params (float T, Vector3 V)[] keys)
    {
        int t = a.AddTrack(Animation.TrackType.Value);
        a.TrackSetPath(t, new NodePath(path));
        a.TrackSetInterpolationType(t, Animation.InterpolationType.Linear);
        foreach (var (time, val) in keys)
            a.TrackInsertKey(t, time, val);
    }

    private static Vector3 R(float x, float y, float z) => new(x, y, z);

    private static Animation Base(float len)
    {
        var a = new Animation { Length = len, LoopMode = Animation.LoopModeEnum.Linear };
        return a;
    }

    /// <summary>Pokojné státie: jemné dýchanie trupu, pohľad po okolí.</summary>
    private static Animation Idle()
    {
        var a = Base(2.4f);
        Track(a, "Body:position", (0f, new Vector3(0, 0f, 0)), (1.2f, new Vector3(0, 0.012f, 0)), (2.4f, new Vector3(0, 0f, 0)));
        Track(a, "Body/TorsoPivot:rotation", (0f, R(0.02f, 0, 0)), (1.2f, R(0.045f, 0.03f, 0)), (2.4f, R(0.02f, 0, 0)));
        Track(a, "Body/TorsoPivot/HeadPivot:rotation", (0f, R(0, -0.05f, 0)), (1.2f, R(0.02f, 0.14f, 0)), (2.4f, R(0, -0.05f, 0)));
        Track(a, "Body/TorsoPivot/ShoulderL:rotation", (0f, R(-0.03f, 0, -0.04f)), (1.2f, R(-0.01f, 0, -0.03f)), (2.4f, R(-0.03f, 0, -0.04f)));
        Track(a, "Body/TorsoPivot/ShoulderR:rotation", (0f, R(-0.03f, 0, 0.04f)), (1.2f, R(-0.01f, 0, 0.03f)), (2.4f, R(-0.03f, 0, 0.04f)));
        Track(a, "Body/TorsoPivot/ShoulderL/ElbowL:rotation", (0f, R(-0.25f, 0, 0)), (2.4f, R(-0.25f, 0, 0)));
        Track(a, "Body/TorsoPivot/ShoulderR/ElbowR:rotation", (0f, R(-0.25f, 0, 0)), (2.4f, R(-0.25f, 0, 0)));
        return a;
    }

    /// <summary>Chôdza: protichodný švih rúk a nôh, pokrčenie kolien, kývanie tela.</summary>
    private static Animation Walk()
    {
        var a = Base(0.8f);
        Track(a, "Body:position", (0f, new Vector3(0, 0f, 0)), (0.2f, new Vector3(0, 0.035f, 0)), (0.4f, new Vector3(0, 0f, 0)), (0.6f, new Vector3(0, 0.035f, 0)), (0.8f, new Vector3(0, 0f, 0)));
        Track(a, "Body/HipL:rotation", (0f, R(-0.50f, 0, 0)), (0.2f, R(0, 0, 0)), (0.4f, R(0.50f, 0, 0)), (0.6f, R(0, 0, 0)), (0.8f, R(-0.50f, 0, 0)));
        Track(a, "Body/HipR:rotation", (0f, R(0.50f, 0, 0)), (0.2f, R(0, 0, 0)), (0.4f, R(-0.50f, 0, 0)), (0.6f, R(0, 0, 0)), (0.8f, R(0.50f, 0, 0)));
        Track(a, "Body/HipL/KneeL:rotation", (0f, R(0.15f, 0, 0)), (0.2f, R(0.70f, 0, 0)), (0.4f, R(0.15f, 0, 0)), (0.6f, R(0.05f, 0, 0)), (0.8f, R(0.15f, 0, 0)));
        Track(a, "Body/HipR/KneeR:rotation", (0f, R(0.15f, 0, 0)), (0.2f, R(0.05f, 0, 0)), (0.4f, R(0.15f, 0, 0)), (0.6f, R(0.70f, 0, 0)), (0.8f, R(0.15f, 0, 0)));
        Track(a, "Body/TorsoPivot:rotation", (0f, R(0.06f, 0.08f, 0)), (0.4f, R(0.06f, -0.08f, 0)), (0.8f, R(0.06f, 0.08f, 0)));
        Track(a, "Body/TorsoPivot/ShoulderL:rotation", (0f, R(0.45f, 0, -0.05f)), (0.4f, R(-0.45f, 0, -0.05f)), (0.8f, R(0.45f, 0, -0.05f)));
        Track(a, "Body/TorsoPivot/ShoulderR:rotation", (0f, R(-0.45f, 0, 0.05f)), (0.4f, R(0.45f, 0, 0.05f)), (0.8f, R(-0.45f, 0, 0.05f)));
        Track(a, "Body/TorsoPivot/ShoulderL/ElbowL:rotation", (0f, R(-0.35f, 0, 0)), (0.4f, R(-0.55f, 0, 0)), (0.8f, R(-0.35f, 0, 0)));
        Track(a, "Body/TorsoPivot/ShoulderR/ElbowR:rotation", (0f, R(-0.55f, 0, 0)), (0.4f, R(-0.35f, 0, 0)), (0.8f, R(-0.55f, 0, 0)));
        Track(a, "Body/TorsoPivot/HeadPivot:rotation", (0f, R(0.05f, 0, 0)), (0.8f, R(0.05f, 0, 0)));
        return a;
    }

    /// <summary>Rozprávanie: gestá rukami, prikývnutie hlavou, pokrčenie plecami.</summary>
    private static Animation Talk()
    {
        var a = Base(1.8f);
        Track(a, "Body:position", (0f, new Vector3(0, 0f, 0)), (0.9f, new Vector3(0, 0.035f, 0)), (1.8f, new Vector3(0, 0f, 0)));
        Track(a, "Body/TorsoPivot:rotation", (0f, R(0.05f, -0.06f, 0)), (0.45f, R(0.10f, 0.05f, 0)), (0.9f, R(0.04f, 0, 0)), (1.35f, R(0.09f, -0.04f, 0)), (1.8f, R(0.05f, -0.06f, 0)));
        Track(a, "Body/TorsoPivot/ShoulderR:rotation", (0f, R(-0.90f, 0, 0.25f)), (0.45f, R(-1.25f, 0, 0.55f)), (0.9f, R(-0.80f, 0, 0.20f)), (1.35f, R(-1.20f, 0, 0.50f)), (1.8f, R(-0.90f, 0, 0.25f)));
        Track(a, "Body/TorsoPivot/ShoulderL:rotation", (0f, R(-0.35f, 0, -0.20f)), (0.45f, R(-0.70f, 0, -0.45f)), (0.9f, R(-0.40f, 0, -0.20f)), (1.35f, R(-1.00f, 0, -0.30f)), (1.8f, R(-0.35f, 0, -0.20f)));
        Track(a, "Body/TorsoPivot/ShoulderR/ElbowR:rotation", (0f, R(-0.50f, 0, 0)), (0.45f, R(-0.90f, 0, 0)), (0.9f, R(-0.40f, 0, 0)), (1.35f, R(-0.80f, 0, 0)), (1.8f, R(-0.50f, 0, 0)));
        Track(a, "Body/TorsoPivot/ShoulderL/ElbowL:rotation", (0f, R(-0.60f, 0, 0)), (0.45f, R(-0.40f, 0, 0)), (0.9f, R(-0.90f, 0, 0)), (1.35f, R(-0.50f, 0, 0)), (1.8f, R(-0.60f, 0, 0)));
        Track(a, "Body/TorsoPivot/HeadPivot:rotation", (0f, R(0f, -0.10f, 0)), (0.45f, R(0.10f, 0.08f, 0)), (0.9f, R(0f, -0.06f, 0)), (1.35f, R(0.12f, 0.10f, 0)), (1.8f, R(0f, -0.10f, 0)));
        return a;
    }

    /// <summary>Sedenie v aute: pevný úchop palubovky/dverí, trasenie, pohľady do zrkadiel.</summary>
    private static Animation Panic()
    {
        var a = Base(0.9f);
        Track(a, "Body:position", (0f, new Vector3(0, 0f, 0)), (0.3f, new Vector3(0, 0.015f, 0)), (0.6f, new Vector3(0, 0f, 0)), (0.9f, new Vector3(0, 0.010f, 0)));
        Track(a, "Body/HipL:rotation", (0f, R(-1.35f, 0, -0.06f)), (0.9f, R(-1.35f, 0, -0.06f)));
        Track(a, "Body/HipR:rotation", (0f, R(-1.35f, 0, 0.06f)), (0.9f, R(-1.35f, 0, 0.06f)));
        Track(a, "Body/HipL/KneeL:rotation", (0f, R(1.25f, 0, 0)), (0.9f, R(1.25f, 0, 0)));
        Track(a, "Body/HipR/KneeR:rotation", (0f, R(1.25f, 0, 0)), (0.9f, R(1.25f, 0, 0)));
        Track(a, "Body/TorsoPivot:rotation", (0f, R(0.22f, 0, 0)), (0.3f, R(0.30f, 0.04f, 0.06f)), (0.6f, R(0.20f, -0.03f, -0.05f)), (0.9f, R(0.28f, 0.02f, 0.03f)));
        Track(a, "Body/TorsoPivot/ShoulderL:rotation", (0f, R(-1.15f, 0, 0.15f)), (0.3f, R(-1.30f, 0, 0.30f)), (0.6f, R(-1.05f, 0, 0.10f)), (0.9f, R(-1.25f, 0, 0.25f)));
        Track(a, "Body/TorsoPivot/ShoulderR:rotation", (0f, R(-1.20f, 0, -0.25f)), (0.3f, R(-1.05f, 0, -0.10f)), (0.6f, R(-1.35f, 0, -0.30f)), (0.9f, R(-1.15f, 0, -0.15f)));
        Track(a, "Body/TorsoPivot/ShoulderL/ElbowL:rotation", (0f, R(-0.25f, 0, 0)), (0.45f, R(-0.40f, 0, 0)), (0.9f, R(-0.25f, 0, 0)));
        Track(a, "Body/TorsoPivot/ShoulderR/ElbowR:rotation", (0f, R(-0.30f, 0, 0)), (0.45f, R(-0.20f, 0, 0)), (0.9f, R(-0.30f, 0, 0)));
        Track(a, "Body/TorsoPivot/HeadPivot:rotation", (0f, R(0.15f, 0f, 0)), (0.3f, R(0.05f, 0.15f, 0)), (0.6f, R(0.20f, -0.12f, 0)), (0.9f, R(0.08f, 0.05f, 0)));
        return a;
    }

    /// <summary>Oprete sa o kapotu: založené ruky, pohľad na mesto, pokojné státie.</summary>
    private static Animation Smoke()
    {
        var a = Base(2.6f);
        Track(a, "Body:position", (0f, new Vector3(0, -0.01f, -0.05f)), (1.3f, new Vector3(0, 0.002f, -0.05f)), (2.6f, new Vector3(0, -0.01f, -0.05f)));
        Track(a, "Body/HipL:rotation", (0f, R(0.12f, 0, -0.04f)), (2.6f, R(0.12f, 0, -0.04f)));
        Track(a, "Body/HipR:rotation", (0f, R(-0.08f, 0, 0.04f)), (2.6f, R(-0.08f, 0, 0.04f)));
        Track(a, "Body/HipR/KneeR:rotation", (0f, R(0.15f, 0, 0)), (2.6f, R(0.15f, 0, 0)));
        Track(a, "Body/TorsoPivot:rotation", (0f, R(-0.14f, 0, 0)), (1.3f, R(-0.12f, 0.04f, 0)), (2.6f, R(-0.14f, 0, 0)));
        Track(a, "Body/TorsoPivot/ShoulderL:rotation", (0f, R(-0.55f, 0, 0.55f)), (2.6f, R(-0.55f, 0, 0.55f)));
        Track(a, "Body/TorsoPivot/ShoulderR:rotation", (0f, R(-0.45f, 0, -0.50f)), (2.6f, R(-0.45f, 0, -0.50f)));
        Track(a, "Body/TorsoPivot/ShoulderL/ElbowL:rotation", (0f, R(-1.15f, 0, 0)), (2.6f, R(-1.15f, 0, 0)));
        Track(a, "Body/TorsoPivot/ShoulderR/ElbowR:rotation", (0f, R(-1.30f, 0, 0)), (2.6f, R(-1.30f, 0, 0)));
        Track(a, "Body/TorsoPivot/HeadPivot:rotation", (0f, R(-0.08f, -0.20f, 0)), (1.3f, R(-0.04f, 0.15f, 0)), (2.6f, R(-0.08f, -0.20f, 0)));
        return a;
    }
}
