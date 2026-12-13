using System;
using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Jeden riadok cutscény: kto hovorí, slovenský text, animácie oboch postáv
/// a typ kamery. OnStart spustí javiskovú akciu (presun, svetlo, auto…).
/// </summary>
public sealed class CutsceneLine
{
    public string Speaker = "";   // "JA" | "PETER" | ""
    public string Text = "";
    public string AnimJa = "IdleBreathe";
    public string AnimPeter = "TalkGesture";
    public CutsceneManager.ShotKind Shot = CutsceneManager.ShotKind.TwoShot;
    public Action OnStart;
}

/// <summary>
/// Filmové scénky v engine: Tween kamera (cez rameno, nízky hero záber na
/// Octaviu, dvojsnímok, kamera do auta), titulkový pás s odznakom JA /
/// PETER, písanie textu po písmenkách, procedurálne hlasové blipy a
/// preskočenie [SPACE / F]. Počas scénky Main vypne ovládanie auta.
/// </summary>
public partial class CutsceneManager : Node
{
    public enum ShotKind { TwoShot, OverShoulderJa, OverShoulderPeter, CloseJa, ClosePeter, HeroCar, PassengerCam, Wide }

    public bool Playing { get; private set; }

    private Camera3D _cam;
    private CharacterRig _ja, _peter;
    private PlayerVehicle _car;
    private Node3D _lookTarget;

    private IReadOnlyList<CutsceneLine> _lines;
    private int _idx;
    private float _lineT, _lineDur, _typeT;
    private Action _onDone;
    private Tween _camTween, _lookTween;

    private CanvasLayer _ui;
    private Panel _subPanel, _badge;
    private Label _badgeText, _subtitle, _hint;
    private ColorRect _barTop, _barBottom;
    private AudioStreamPlayer _blip;
    private AudioStreamWav _blipJa, _blipPeter;
    private int _lastBlipChar = -1;

    public void Setup(Camera3D cam, CharacterRig ja, CharacterRig peter, PlayerVehicle car)
    {
        _cam = cam; _ja = ja; _peter = peter; _car = car;
        _lookTarget = new Node3D { Name = "CutsceneLookTarget" };
        AddChild(_lookTarget);
        _blip = new AudioStreamPlayer();
        AddChild(_blip);
        _blipJa = MakeBlip(620f);
        _blipPeter = MakeBlip(430f);
        BuildUI();
    }

    // ---------- prehrávanie ----------

    public void Play(IReadOnlyList<CutsceneLine> lines, Action onDone)
    {
        if (_cam == null || lines == null || lines.Count == 0) { onDone?.Invoke(); return; }
        _lines = lines;
        _onDone = onDone;
        _idx = -1;
        Playing = true;
        _ui.Visible = true;
        SetBars(54f);
        NextLine();
    }

    public void Skip()
    {
        if (!Playing) return;
        Finish();
    }

    private void NextLine()
    {
        _idx++;
        if (_idx >= _lines.Count) { Finish(); return; }
        var line = _lines[_idx];
        _lineT = 0;
        _typeT = 0;
        _lastBlipChar = -1;
        _lineDur = Mathf.Max(2.4f, line.Text.Length * 0.065f);
        line.OnStart?.Invoke();
        if (!string.IsNullOrEmpty(line.AnimJa)) _ja?.PlayAnim(line.AnimJa);
        if (!string.IsNullOrEmpty(line.AnimPeter)) _peter?.PlayAnim(line.AnimPeter);

        bool ja = line.Speaker == "JA";
        _badgeText.Text = string.IsNullOrEmpty(line.Speaker) ? "·" : line.Speaker;
        _badge.Visible = !string.IsNullOrEmpty(line.Speaker);
        var sb = (StyleBoxFlat)_badge.GetThemeStylebox("panel");
        sb.BgColor = ja ? new Color(0.10f, 0.30f, 0.62f, 0.95f) : new Color(0.85f, 0.42f, 0.05f, 0.95f);
        _subtitle.Text = "";
        MoveCameraTo(line.Shot);
    }

    private void Finish()
    {
        Playing = false;
        _camTween?.Kill();
        _lookTween?.Kill();
        _ja?.PlayAnim("IdleBreathe");
        _peter?.PlayAnim("IdleBreathe");
        if (_ui != null) _ui.Visible = false;
        var cb = _onDone;
        _onDone = null;
        _lines = null;
        cb?.Invoke();
    }

    public override void _Process(double delta)
    {
        if (!Playing || _lines == null) return;
        float dt = (float)delta;
        _lineT += dt;
        _typeT += dt;
        var line = _lines[_idx];

        int chars = Mathf.Min(line.Text.Length, (int)(_typeT * 38f));
        if (chars > _lastBlipChar && chars < line.Text.Length && chars % 3 == 0 && !string.IsNullOrEmpty(line.Speaker))
        {
            _lastBlipChar = chars;
            _blip.Stream = line.Speaker == "JA" ? _blipJa : _blipPeter;
            _blip.PitchScale = 0.95f + (chars % 5) * 0.03f;
            _blip.Play();
        }
        if (_subtitle.Text.Length != chars)
            _subtitle.Text = line.Text.Substring(0, chars);

        // jemné ručnéotrasenie kamery, aby záber nebol mŕtvy
        if (_cam != null && _lookTarget != null)
        {
            var lp = _lookTarget.GlobalPosition;
            var shake = new Vector3(
                Mathf.Sin(_lineT * 1.7f) * 0.015f,
                Mathf.Sin(_lineT * 2.3f + 1.0f) * 0.012f, 0);
            _cam.LookAt(lp + shake);
        }

        if (_lineT >= _lineDur) NextLine();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Playing) return;
        if (@event is InputEventKey k && k.Pressed && !k.Echo &&
            (k.PhysicalKeycode == Key.Space || k.PhysicalKeycode == Key.F || k.Keycode == Key.Space))
        {
            Skip();
            GetViewport().SetInputAsHandled();
        }
    }

    // ---------- kamera ----------

    private static Vector3 FacingOf(Node3D n)
    {
        if (n == null) return Vector3.Forward * -1f;
        var b = n.GlobalTransform.Basis;
        var f = new Vector3(b.Z.X, 0, b.Z.Z);
        return f.LengthSquared() > 1e-6f ? f.Normalized() : new Vector3(0, 0, 1);
    }

    private static Vector3 RightOf(Node3D n)
    {
        var f = FacingOf(n);
        return new Vector3(f.Z, 0, -f.X);
    }

    private void MoveCameraTo(ShotKind shot)
    {
        Vector3 jaP = _ja != null ? _ja.GlobalPosition : (_car != null ? new Vector3(_car.X, _car.Y, _car.Z) : Vector3.Zero);
        Vector3 peP = _peter != null ? _peter.GlobalPosition : jaP;
        Vector3 carP = _car != null ? new Vector3(_car.X, _car.Y, _car.Z) : (jaP + peP) * 0.5f;
        Vector3 carF = _car != null ? new Vector3(Mathf.Sin(_car.Heading), 0, Mathf.Cos(_car.Heading)) : Vector3.Forward * -1f;
        Vector3 carR = new(carF.Z, 0, -carF.X);

        Vector3 camPos, look;
        switch (shot)
        {
            case ShotKind.TwoShot:
            {
                Vector3 mid = (jaP + peP) * 0.5f;
                Vector3 side = peP - jaP; side.Y = 0;
                side = side.LengthSquared() > 1e-4f ? side.Normalized() : Vector3.Right;
                Vector3 perp = new(-side.Z, 0, side.X);
                camPos = mid + perp * 4.2f + Vector3.Up * 1.9f - side * 0.4f;
                look = mid + Vector3.Up * 1.25f;
                break;
            }
            case ShotKind.OverShoulderJa:
                camPos = jaP + Vector3.Up * 1.68f - FacingOf(_ja) * 0.85f + RightOf(_ja) * 0.42f;
                look = peP + Vector3.Up * 1.3f;
                break;
            case ShotKind.OverShoulderPeter:
                camPos = peP + Vector3.Up * 1.68f - FacingOf(_peter) * 0.85f + RightOf(_peter) * 0.42f;
                look = jaP + Vector3.Up * 1.3f;
                break;
            case ShotKind.CloseJa:
                camPos = jaP + FacingOf(_ja) * 1.7f + RightOf(_ja) * 0.55f + Vector3.Up * 1.66f;
                look = jaP + Vector3.Up * 1.52f;
                break;
            case ShotKind.ClosePeter:
                camPos = peP + FacingOf(_peter) * 1.7f + RightOf(_peter) * 0.55f + Vector3.Up * 1.66f;
                look = peP + Vector3.Up * 1.52f;
                break;
            case ShotKind.HeroCar:
                camPos = carP + carF * 5.6f + carR * 3.2f + Vector3.Up * 0.75f;
                look = carP + Vector3.Up * 0.85f;
                break;
            case ShotKind.PassengerCam:
            {
                Vector3 seat = CarLocalToWorld(new Vector3(0.40f, 1.25f, 0.05f));
                camPos = seat + carR * -1.5f + carF * 1.1f + Vector3.Up * 0.25f;
                look = seat + Vector3.Up * 0.25f;
                break;
            }
            default: // Wide
                camPos = carP + carF * -9f + carR * 7f + Vector3.Up * 4.5f;
                look = carP + Vector3.Up * 1.0f;
                break;
        }

        _camTween?.Kill();
        _lookTween?.Kill();
        _camTween = CreateTween();
        _camTween.SetParallel(true);
        _camTween.TweenProperty(_cam, "global_position", camPos, 1.35f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
        _lookTween = CreateTween();
        _lookTween.TweenProperty(_lookTarget, "global_position", look, 1.35f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
    }

    private Vector3 CarLocalToWorld(Vector3 local)
    {
        if (_car == null) return local;
        var basis = Basis.FromEuler(new Vector3(0, _car.Heading, 0));
        return new Vector3(_car.X, _car.Y, _car.Z) + basis * local;
    }

    /// <summary>Prevezme kameru späť hre (volá Main po skončení scénky).</summary>
    public void ReleaseCamera()
    {
        _camTween?.Kill();
        _lookTween?.Kill();
    }

    // ---------- javiskový pohyb rigov ----------

    /// <summary>Presunie rig (napr. Peter beží na vlak) s Walk animáciou.</summary>
    public void MoveRig(CharacterRig rig, Vector3 to, float speed = 3.2f, string anim = "Walk")
    {
        if (rig == null) return;
        rig.PlayAnim(anim, 1.15f);
        float dist = rig.GlobalPosition.DistanceTo(to);
        float dur = Mathf.Max(0.4f, dist / Mathf.Max(0.5f, speed));
        var tw = CreateTween();
        tw.TweenProperty(rig, "global_position", to, dur).SetTrans(Tween.TransitionType.Linear);
        tw.TweenCallback(Callable.From(() => rig.PlayAnim("IdleBreathe")));
    }

    // ---------- titulky UI ----------

    private void BuildUI()
    {
        _ui = new CanvasLayer { Layer = 30, Visible = false };
        AddChild(_ui);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _ui.AddChild(root);

        _barTop = new ColorRect { Color = new Color(0, 0, 0, 0.96f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _barTop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _barTop.OffsetBottom = 54;
        root.AddChild(_barTop);
        _barBottom = new ColorRect { Color = new Color(0, 0, 0, 0.96f), MouseFilter = Control.MouseFilterEnum.Ignore };
        _barBottom.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _barBottom.OffsetTop = -54;
        root.AddChild(_barBottom);

        _subPanel = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        _subPanel.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
        _subPanel.Position = new Vector2(-460, -158);
        _subPanel.Size = new Vector2(920, 92);
        _subPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.03f, 0.05f, 0.82f),
            CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10,
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            BorderColor = new Color(1, 1, 1, 0.14f),
        });
        root.AddChild(_subPanel);

        _badge = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore, Position = new Vector2(14, 12), Size = new Vector2(96, 30) };
        _badge.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.85f, 0.42f, 0.05f, 0.95f),
            CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6,
        });
        _subPanel.AddChild(_badge);
        _badgeText = new Label
        {
            Text = "PETER",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _badgeText.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _badgeText.AddThemeFontSizeOverride("font_size", 17);
        _badgeText.AddThemeColorOverride("font_color", Colors.White);
        _badge.AddChild(_badgeText);

        _subtitle = new Label
        {
            Position = new Vector2(126, 8),
            Size = new Vector2(780, 76),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _subtitle.AddThemeFontSizeOverride("font_size", 21);
        _subtitle.AddThemeColorOverride("font_color", new Color(0.95f, 0.96f, 0.95f));
        _subtitle.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        _subtitle.AddThemeConstantOverride("outline_size", 4);
        _subtitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _subtitle.VerticalAlignment = VerticalAlignment.Center;
        _subPanel.AddChild(_subtitle);

        _hint = new Label
        {
            Text = "[SPACE / F] Preskočiť",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        _hint.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        _hint.Position = new Vector2(-300, -44);
        _hint.Size = new Vector2(280, 26);
        _hint.AddThemeFontSizeOverride("font_size", 15);
        _hint.AddThemeColorOverride("font_color", new Color(0.8f, 0.82f, 0.85f, 0.85f));
        root.AddChild(_hint);
    }

    private void SetBars(float h)
    {
        _barTop.OffsetBottom = h;
        _barBottom.OffsetTop = -h;
    }

    private static AudioStreamWav MakeBlip(float freq)
    {
        const int rate = 22050;
        int n = rate / 20; // 0,05 s
        var data = new byte[n * 2];
        for (int i = 0; i < n; i++)
        {
            float env = 1f - (float)i / n;
            float v = Mathf.Sin(Mathf.Tau * freq * i / rate) * 0.35f * env;
            short s = (short)(v * 32767f);
            data[i * 2] = (byte)(s & 0xFF);
            data[i * 2 + 1] = (byte)((s >> 8) & 0xFF);
        }
        return new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = rate,
            Stereo = false,
            Data = data,
        };
    }
}
