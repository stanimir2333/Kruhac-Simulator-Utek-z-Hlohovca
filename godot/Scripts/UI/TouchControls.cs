using System.Collections.Generic;
using Godot;

namespace Kruhac;

/// <summary>
/// Dotykové ovládanie pre mobily: ľavý joystick = riadenie (auto) / chôdza
/// (pešo), pravé kruhové tlačidlá = PLLN (plyn), BRZDA, RÚČKA (ručná brzda),
/// plus malé REŠTART, MAPA, ZBRAŇ a ŠTART/PEŠO. Ukáže sa len na dotykovej
/// obrazovke. Tlačidlá injektujú skutočné InputEventKey /
/// InputEventMouseButton cez Input.ParseInputEvent, takže Main, PlayerVehicle,
/// OnFoot aj WeaponSystem čítajú bežný vstup a klávesnica na desktope ostáva
/// nedotknutá. Pohľad pešo = ťahanie po voľnej ploche (priamo OnFoot.Look).
/// </summary>
public partial class TouchControls : CanvasLayer
{
    private TouchPad _pad;

    /// <summary>Ťahanie prstom po voľnej ploche (delta v pixeloch) — Main to
    /// posiela do OnFoot.Look, nezávisle od myši a MouseMode.</summary>
    public System.Action<Vector2> Look
    {
        get => _pad?.OnLook;
        set { if (_pad != null) _pad.OnLook = value; }
    }

    /// <summary>Peší režim: ťahanie po obrazovke otáča kamerou.</summary>
    public bool LookMode
    {
        get => _pad?.LookMode ?? false;
        set { if (_pad != null) _pad.LookMode = value; }
    }

    /// <summary>Pauza (nastavenia/garáž): ovládanie skryté, klávesy pustené.</summary>
    public bool Paused
    {
        get => _pad?.Paused ?? false;
        set { if (_pad != null) _pad.Paused = value; }
    }

    /// <summary>True ak je dotykové ovládanie naozaj zapnuté (dotyková obrazovka).</summary>
    public bool Enabled => _pad?.TouchEnabled ?? false;

    public void Init()
    {
        Layer = 15;
        bool touch = DisplayServer.IsTouchscreenAvailable()
                     || OS.HasFeature("mobile") || OS.HasFeature("android")
                     || System.Array.IndexOf(OS.GetCmdlineUserArgs(), "--touchui") >= 0;
        _pad = new TouchPad();
        AddChild(_pad);
        _pad.Init(touch);
    }

    public override void _ExitTree()
    {
        if (_pad != null)
        {
            _pad.QueueFree();
            _pad = null;
        }
    }
}

/// <summary>Vlastná plocha s joystickom a tlačidlami (kreslenie + dotyky).</summary>
internal partial class TouchPad : Control
{
    private const float DeadZone = 0.30f;

    private sealed class Btn
    {
        public string Label;
        public Vector2 Center;   // kruhové tlačidlo
        public float Radius;
        public Rect2 Rect;       // obdĺžnikové tlačidlo
        public bool Round;
        public Key Key;          // injektovaný kláves (None = akcia myši)
        public bool Fire;        // strieľanie = ľavé tlačidlo myši
        public bool OneShot;     // krátke stlačenie (REŠTART, MAPA, ŠTART)
        public bool Held;
        public int Finger = -1;
        public float ReleaseIn;
    }

    private readonly List<Btn> _btns = new();
    private static readonly Dictionary<Key, bool> _down = new();
    private int _joyId = -1, _lookId = -1;
    private Vector2 _joyCenter, _joyKnob, _lookLast, _vpSize;
    private float _joyRadius = 76f;
    private bool _fireDown, _enabled, _paused, _lookMode;

    /// <summary>Callback pre ťahanie pohľadu (Main → OnFoot.Look).</summary>
    public System.Action<Vector2> OnLook;

    /// <summary>Peší režim: vypne emuláciu myši z dotykov (nech ťahanie
    /// nekliká po HUD); pohľad ide priamo cez OnLook.</summary>
    public bool LookMode
    {
        get => _lookMode;
        set
        {
            _lookMode = value;
            Input.EmulateMouseFromTouch = !value;
            if (!value) _lookId = -1;
        }
    }

    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            Visible = _enabled && !value;
            if (value) ReleaseAll();
        }
    }

    /// <summary>Či je dotykové ovládanie aktívne (Hud podľa toho posúva panely).</summary>
    public bool TouchEnabled { get; private set; }

    public void Init(bool enabled)
    {
        _enabled = enabled;
        TouchEnabled = enabled;
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        GetViewport().SizeChanged += Layout;
        Layout();
    }

    // ---------- rozloženie (na šírku) ----------
    private void Layout()
    {
        _vpSize = GetViewport().GetVisibleRect().Size;
        _joyRadius = Mathf.Max(58f, _vpSize.Y * 0.11f);
        _joyCenter = new Vector2(_joyRadius + 44f, _vpSize.Y - _joyRadius - 44f);
        _joyKnob = Vector2.Zero;

        _btns.Clear();
        float r = Mathf.Max(44f, _vpSize.Y * 0.085f);
        // pravá skupina: plyn / brzda / ručná + F (kampaň, Peter, interakcia)
        _btns.Add(new Btn { Label = "PLLN", Round = true, Key = Key.W,
            Center = new Vector2(_vpSize.X - r - 40f, _vpSize.Y * 0.55f), Radius = r });
        _btns.Add(new Btn { Label = "BRZDA", Round = true, Key = Key.S,
            Center = new Vector2(_vpSize.X - r * 2.9f - 40f, _vpSize.Y * 0.75f), Radius = r * 0.9f });
        _btns.Add(new Btn { Label = "RÚČKA", Round = true, Key = Key.Space,
            Center = new Vector2(_vpSize.X - r * 1.4f - 40f, _vpSize.Y * 0.90f), Radius = r * 0.7f });
        _btns.Add(new Btn { Label = "F", Round = true, Key = Key.F, OneShot = true,
            Center = new Vector2(_vpSize.X - r * 3.3f - 40f, _vpSize.Y * 0.93f), Radius = r * 0.62f });

        // horná lišta vpravo: ZBRAŇ / MAPA / REŠTART / ESC
        float bw = 130f, bh = 50f, gap = 10f;
        float x = _vpSize.X - bw - 14f;
        _btns.Add(new Btn { Label = "ZBRAŇ", Fire = true, Rect = new Rect2(x, 14f, bw, bh) });
        x -= bw + gap;
        _btns.Add(new Btn { Label = "MAPA", Key = Key.M, OneShot = true, Rect = new Rect2(x, 14f, bw, bh) });
        x -= bw + gap;
        _btns.Add(new Btn { Label = "REŠTART", Key = Key.R, OneShot = true, Rect = new Rect2(x, 14f, bw, bh) });
        x -= bw + gap;
        _btns.Add(new Btn { Label = "ESC", Key = Key.Escape, OneShot = true, Rect = new Rect2(x, 14f, bw, bh) });

        // štart z menu / prehodenie do pešieho režimu
        _btns.Add(new Btn { Label = "ŠTART/PEŠO", Key = Key.Enter, OneShot = true,
            Rect = new Rect2(14f, 14f, 195f, bh) });
        QueueRedraw();
    }

    // ---------- vstup ----------
    public override void _Input(InputEvent @event)
    {
        if (!Visible || _paused) return;
        switch (@event)
        {
            case InputEventScreenTouch t: OnTouch(t); break;
            case InputEventScreenDrag d: OnDrag(d); break;
        }
    }

    private void OnTouch(InputEventScreenTouch t)
    {
        Vector2 p = t.Position;
        if (t.Pressed)
        {
            // joystick vľavo dole
            if (_joyId < 0 && p.DistanceTo(_joyCenter) <= _joyRadius * 1.5f)
            {
                _joyId = t.Index;
                UpdateJoy(p);
                return;
            }
            foreach (var b in _btns)
            {
                if (!Hit(b, p)) continue;
                b.Held = true;
                b.Finger = t.Index;
                Press(b);
                return;
            }
            // voľná plocha = ťahanie pohľadu (iba pešo)
            if (_lookId < 0)
            {
                _lookId = t.Index;
                _lookLast = p;
            }
            return;
        }

        // pustený prst
        if (t.Index == _joyId)
        {
            _joyId = -1;
            UpdateJoy(Vector2.Zero);
        }
        else if (t.Index == _lookId)
        {
            _lookId = -1;
        }
        foreach (var b in _btns)
        {
            if (b.Finger != t.Index) continue;
            b.Finger = -1;
            b.Held = false;
            Release(b);
        }
    }

    private void OnDrag(InputEventScreenDrag d)
    {
        if (d.Index == _joyId)
        {
            UpdateJoy(d.Position);
        }
        else if (d.Index == _lookId && _lookMode)
        {
            // pohľad pešo: priamo do OnFoot.Look (nezávislé od myši a MouseMode)
            OnLook?.Invoke(d.Relative);
        }
    }

    private void UpdateJoy(Vector2 p)
    {
        Vector2 v = p == Vector2.Zero ? Vector2.Zero : p - _joyCenter;
        float len = v.Length();
        if (len > _joyRadius) v = v / len * _joyRadius;
        _joyKnob = v;
        float x = v.X / _joyRadius, y = v.Y / _joyRadius;
        // os X = riadenie/chôdza do strán, os Y = plyn/dozadu — rovnaké
        // klávesy ako na klávesnici, takže funguje v aute aj pešo
        SendKey(Key.D, x > DeadZone);
        SendKey(Key.A, x < -DeadZone);
        SendKey(Key.S, y > DeadZone);
        SendKey(Key.W, y < -DeadZone);
        QueueRedraw();
    }

    private void Press(Btn b)
    {
        if (b.Fire)
        {
            if (!_fireDown)
            {
                _fireDown = true;
                SendMouse(true);
            }
            return;
        }
        SendKey(b.Key, true);
        if (b.OneShot) b.ReleaseIn = 0.09f;
    }

    private void Release(Btn b)
    {
        if (b.Fire)
        {
            if (_fireDown)
            {
                _fireDown = false;
                SendMouse(false);
            }
            return;
        }
        if (!b.OneShot) SendKey(b.Key, false);
    }

    public override void _Process(double delta)
    {
        if (!Visible || _paused) return;
        bool dirty = false;
        foreach (var b in _btns)
        {
            if (b.ReleaseIn <= 0f) continue;
            b.ReleaseIn -= (float)delta;
            if (b.ReleaseIn <= 0f)
            {
                SendKey(b.Key, false);
                dirty = true;
            }
        }
        if (dirty) QueueRedraw();
    }

    private void ReleaseAll()
    {
        foreach (var b in _btns)
        {
            if (b.Held)
            {
                b.Held = false;
                b.Finger = -1;
                Release(b);
            }
            else if (b.ReleaseIn > 0f)
            {
                b.ReleaseIn = 0f;
                SendKey(b.Key, false);
            }
        }
        _joyId = -1;
        _lookId = -1;
        SendKey(Key.W, false);
        SendKey(Key.A, false);
        SendKey(Key.S, false);
        SendKey(Key.D, false);
        if (_fireDown)
        {
            _fireDown = false;
            SendMouse(false);
        }
        _joyKnob = Vector2.Zero;
        QueueRedraw();
    }

    private static bool Hit(Btn b, Vector2 p)
    {
        if (b.Round) return p.DistanceTo(b.Center) <= b.Radius * 1.25f;
        var r = new Rect2(b.Rect.Position - new Vector2(8, 8), b.Rect.Size + new Vector2(16, 16));
        return r.HasPoint(p);
    }

    private static void SendKey(Key k, bool down)
    {
        // dedup: joystick aj tlačidlá zdieľajú rovnaké klávesy
        if (_down.TryGetValue(k, out bool was) && was == down) return;
        _down[k] = down;
        Input.ParseInputEvent(new InputEventKey
        {
            PhysicalKeycode = k,
            Keycode = k,
            Pressed = down,
            Echo = false,
        });
    }

    private static void SendMouse(bool down)
    {
        Input.ParseInputEvent(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left,
            Pressed = down,
        });
    }

    // ---------- kreslenie ----------
    public override void _Draw()
    {
        if (!Visible || _paused) return;
        DrawCircle(_joyCenter, _joyRadius, new Color(1, 1, 1, 0.10f));
        DrawArc(_joyCenter, _joyRadius, 0, Mathf.Tau, 48, new Color(0.7f, 0.85f, 1f, 0.55f), 3f);
        DrawCircle(_joyCenter + _joyKnob, _joyRadius * 0.42f, new Color(0.75f, 0.88f, 1f, 0.45f));
        var font = ThemeDB.FallbackFont;
        foreach (var b in _btns)
        {
            Color fill = b.Held ? new Color(1f, 0.85f, 0.4f, 0.45f) : new Color(1f, 1f, 1f, 0.14f);
            var line = new Color(0.85f, 0.95f, 1f, 0.75f);
            if (b.Round)
            {
                DrawCircle(b.Center, b.Radius, fill);
                DrawArc(b.Center, b.Radius, 0, Mathf.Tau, 40, line, 2.5f);
            }
            else
            {
                DrawRect(b.Rect, fill);
                DrawRect(b.Rect, line, false, 2f);
            }
            int fs = b.Round ? 18 : 15;
            Vector2 c = b.Round ? b.Center : b.Rect.GetCenter();
            DrawString(font, c + new Vector2(0, fs * 0.35f), b.Label,
                HorizontalAlignment.Center, -1, fs, Colors.White);
        }
    }
}
