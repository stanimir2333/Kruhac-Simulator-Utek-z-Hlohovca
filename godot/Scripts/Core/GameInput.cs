using Godot;

namespace Kruhac;

/// <summary>
/// Registrácia vstupných akcií (klávesnica + gamepad). Namiesto pevných kláves
/// v kóde sa všetko riadi cez InputMap akcie — dajú sa tak neskôr prebindať
/// a hra funguje aj s ovládačom.
/// </summary>
public static class GameInput
{
    public const string Accel = "accelerate";
    public const string Brake = "brake";
    public const string SteerLeft = "steer_left";
    public const string SteerRight = "steer_right";
    public const string Handbrake = "handbrake";
    public const string Jump = "jump";
    public const string Sprint = "sprint";
    public const string Interact = "interact";
    public const string RadioPrev = "radio_prev";
    public const string RadioNext = "radio_next";
    public const string Mute = "mute";
    public const string Map = "map";
    public const string Garage = "garage";
    public const string Turbo = "turbo";
    public const string Horn = "horn";
    public const string Restart = "restart";
    public const string Bloom = "bloom";
    public const string Storm = "storm";
    public const string Reload = "reload";
    public const string Pause = "pause";
    public const string Confirm = "confirm";

    private static bool _registered;

    /// <summary>Zaregistruje všetky akcie. Volá Main raz pri štarte.</summary>
    public static void EnsureActions()
    {
        if (_registered) return;
        _registered = true;

        // ---------- klávesnica ----------
        Action(Accel, Key.W, Key.Up);
        Action(Brake, Key.S, Key.Down);
        Action(SteerLeft, Key.A, Key.Left);
        Action(SteerRight, Key.D, Key.Right);
        Action(Handbrake, Key.Space);
        Action(Jump, Key.Space);
        Action(Sprint, Key.Shift);
        Action(Interact, Key.F);
        Action(RadioPrev, Key.Q);
        Action(RadioNext, Key.E);
        Action(Mute, Key.X);
        Action(Map, Key.M);
        Action(Garage, Key.G);
        Action(Turbo, Key.T);
        Action(Horn, Key.H);
        Action(Restart, Key.R);
        Action(Bloom, Key.F3);
        Action(Storm, Key.B);
        Action(Reload, Key.R);
        Action(Pause, Key.Escape);
        Action(Confirm, Key.Enter, Key.KpEnter);
        for (int i = 1; i <= 5; i++)
            Action($"weapon_{i}", (Key)((int)Key.Key1 + i - 1));

        // ---------- gamepad (Xbox layout) ----------
        // ľavá páčka X = riadenie, RT/LT = plyn/brzda, A = ručná/skok,
        // B = klaksón, X = turbo/sprint, Y = interakcia, LB/RB = rádio,
        // Back = mapa, Start = pauza
        AddJoyAxis(SteerLeft, JoyAxis.LeftX, -1f);
        AddJoyAxis(SteerRight, JoyAxis.LeftX, 1f);
        AddJoyAxis(Accel, JoyAxis.TriggerRight, 1f);
        AddJoyAxis(Brake, JoyAxis.TriggerLeft, 1f);
        AddJoyButton(Handbrake, JoyButton.A);
        AddJoyButton(Jump, JoyButton.A);
        AddJoyButton(Sprint, JoyButton.X);
        AddJoyButton(Interact, JoyButton.Y);
        AddJoyButton(RadioPrev, JoyButton.LeftShoulder);
        AddJoyButton(RadioNext, JoyButton.RightShoulder);
        AddJoyButton(Map, JoyButton.Back);
        AddJoyButton(Turbo, JoyButton.X);
        AddJoyButton(Horn, JoyButton.B);
        AddJoyButton(Pause, JoyButton.Start);
    }

    private static void Action(string name, params Key[] keys)
    {
        if (!InputMap.HasAction(name)) InputMap.AddAction(name, 0.2f);
        foreach (Key k in keys)
            InputMap.ActionAddEvent(name, new InputEventKey { PhysicalKeycode = k });
    }

    private static void AddJoyButton(string name, JoyButton button)
    {
        if (!InputMap.HasAction(name)) InputMap.AddAction(name, 0.2f);
        InputMap.ActionAddEvent(name, new InputEventJoypadButton { ButtonIndex = button });
    }

    private static void AddJoyAxis(string name, JoyAxis axis, float value)
    {
        if (!InputMap.HasAction(name)) InputMap.AddAction(name, 0.2f);
        InputMap.ActionAddEvent(name, new InputEventJoypadMotion { Axis = axis, AxisValue = value });
    }
}
