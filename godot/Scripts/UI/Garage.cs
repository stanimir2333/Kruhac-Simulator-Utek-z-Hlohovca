using Godot;

namespace Kruhac;

/// <summary>
/// Garáž [G]: výber auta hráča. Motor patrí typu auta (Octavia = 1.9 TDI,
/// RX-7 = 4-rotorový Wankel), rovnako ako vo web verzii.
/// </summary>
public partial class Garage : CanvasLayer
{
    public bool Open { get; private set; }
    private Control _root;
    private Button _b0, _b1;
    private PlayerVehicle _car;
    private Hud _hud;
    private int _active;

    public void Init(PlayerVehicle car, Hud hud)
    {
        _car = car;
        _hud = hud;
        Layer = 20;
        _root = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        var bg = new ColorRect { Color = new Color(0.01f, 0.02f, 0.03f, 0.88f) };
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(bg);

        var panel = new Panel { Position = new Vector2(330, 160), Size = new Vector2(940, 560) };
        var sb = new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.06f, 0.09f, 0.97f),
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14,
            CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(1f, 0.62f, 0.14f, 0.75f),
        };
        panel.AddThemeStyleboxOverride("panel", sb);
        _root.AddChild(panel);

        Title(panel, "GARÁŽ", 44, new Color(1f, 0.62f, 0.14f), new Rect2(30, 16, 880, 56));
        Title(panel, "Motor patrí typu auta · [1] / [2] vyber · [G] zavri", 17,
            new Color(0.75f, 0.78f, 0.82f), new Rect2(30, 70, 880, 26));

        _b0 = Card(panel, new Rect2(30, 120, 430, 350));
        _b1 = Card(panel, new Rect2(480, 120, 430, 350));
        _b0.Pressed += () => Apply(0);
        _b1.Pressed += () => Apply(1);
        Title(panel, "ESC alebo G zavrie garáž", 15, new Color(0.6f, 0.63f, 0.67f), new Rect2(30, 490, 880, 24));
        Refresh();
    }

    private static Label Title(Control parent, string text, int size, Color color, Rect2 rect)
    {
        var l = new Label
        {
            Text = text,
            Position = rect.Position,
            Size = rect.Size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        parent.AddChild(l);
        return l;
    }

    private static Button Card(Control parent, Rect2 rect)
    {
        var b = new Button
        {
            Position = rect.Position,
            Size = rect.Size,
            Text = "",
            Alignment = HorizontalAlignment.Center,
        };
        b.AddThemeFontSizeOverride("font_size", 17);
        parent.AddChild(b);
        return b;
    }

    public void Toggle()
    {
        if (Open) Close();
        else OpenGarage();
    }

    public void OpenGarage()
    {
        if (Open) return;
        Open = true;
        _root.Visible = true;
        Refresh();
        _hud?.Toast("GARÁŽ · vyber si auto");
    }

    public void Close()
    {
        if (!Open) return;
        Open = false;
        _root.Visible = false;
    }

    private void Apply(int i)
    {        _active = i;
        if (i == 0)
        {
            _car.SetEngine(GameConfig.Tdi);
            _car.SetPaint(new Color(1.0f, 0.55f, 0.05f));
            _hud?.Toast("AUTO: ŠKODA OCTAVIA I · 1.9 TDI");
        }
        else
        {
            _car.SetEngine(GameConfig.Wankel);
            _car.SetPaint(new Color(0.85f, 0.10f, 0.08f));
            _hud?.Toast("AUTO: MAZDA RX-7 FD · 4-ROTOR WANKEL");
        }
        Refresh();
    }

    private void Refresh()
    {
        if (_b0 == null) return;
        _b0.Text = CardText(0);
        _b1.Text = CardText(1);
        _b0.Modulate = _active == 0 ? new Color(0.55f, 1f, 0.55f) : Colors.White;
        _b1.Modulate = _active == 1 ? new Color(0.55f, 1f, 0.55f) : Colors.White;
    }

    private string CardText(int i)
    {
        string mark = _active == i ? "  ★ AKTÍVNE" : "";
        if (i == 0)
            return "ŠKODA OCTAVIA I" + mark + "\n\n1.9 TDI · diesel · 6 prevodov\n\nVMAX 250 km/h\nS TURBOM 300 km/h\n0–100 ≈ 9,5 s\n\nNajbežnejšie slovenské auto.\nPomalý rozbeh, ale udrží celú 513-ku.";
        return "MAZDA RX-7 FD" + mark + "\n\n4-ROTOR WANKEL · benzín · 6 prevodov\n\nVMAX 325 km/h\nS TURBOM 360 km/h\n0–100 ≈ 4,6 s\n\nRotačná bestia: vreskot k 15 000 ot.\nTurbo [T] ženie k 360.";
    }

    public void ApplyIndex(int i) => Apply(Mathf.Clamp(i, 0, 1));
}
