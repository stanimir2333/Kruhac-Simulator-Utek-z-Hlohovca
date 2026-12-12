using System;
using Godot;

namespace Kruhac;

/// <summary>
/// Nastavenia [Esc]: hlasitosť, citlivosť myši, bloom, FPS strop.
/// Ukladá sa do user://kruhac_settings.cfg. Port zjednodušenej časti
/// src/ui/settings.js (web rieši aj VRAM/rozšírenia; Godot si ich drží sám).
/// </summary>
public partial class SettingsPanel : CanvasLayer
{
    public bool Open { get; private set; }
    public float Sensitivity { get; private set; } = 1f;
    public int FpsCap { get; private set; }

    private Control _root;
    private HSlider _vol, _sens;
    private OptionButton _fps;
    private Button _bloom;
    private Action _cycleBloom;
    private const string CfgPath = "user://kruhac_settings.cfg";

    public void Init(Action cycleBloom)
    {
        _cycleBloom = cycleBloom;
        Layer = 22;
        _root = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        var bg = new ColorRect { Color = new Color(0.01f, 0.02f, 0.03f, 0.82f) };
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(bg);

        var panel = new Panel { Position = new Vector2(500, 210), Size = new Vector2(600, 470) };
        var sb = new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.06f, 0.09f, 0.97f),
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14,
            CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.45f, 0.62f, 0.85f, 0.7f),
        };
        panel.AddThemeStyleboxOverride("panel", sb);
        _root.AddChild(panel);

        MkLabel(panel, "NASTAVENIA", 40, new Color(0.8f, 0.9f, 1f), new Rect2(20, 12, 560, 52), HorizontalAlignment.Center);
        MkLabel(panel, "Esc = zavrieť · zmeny sa ukladajú hneď", 15, new Color(0.65f, 0.7f, 0.76f), new Rect2(20, 62, 560, 24), HorizontalAlignment.Center);

        MkLabel(panel, "HLASITOSŤ", 17, Colors.White, new Rect2(50, 105, 200, 24));
        _vol = Slider(panel, new Rect2(50, 135, 500, 24), 0, 1, 0.01f, 0.8f);
        _vol.ValueChanged += ApplyVolume;

        MkLabel(panel, "CITLIVOSŤ MYŠI", 17, Colors.White, new Rect2(50, 175, 300, 24));
        _sens = Slider(panel, new Rect2(50, 205, 500, 24), 0.25f, 2.5f, 0.05f, 1f);
        _sens.ValueChanged += v => { Sensitivity = (float)v; Save(); };

        _bloom = new Button { Position = new Vector2(50, 250), Size = new Vector2(500, 48), Text = "BLOOM: prepnúť (VYP → SLABÝ → JASNÝ)" };
        _bloom.Pressed += () => { _cycleBloom?.Invoke(); };
        panel.AddChild(_bloom);

        MkLabel(panel, "FPS STROP", 17, Colors.White, new Rect2(50, 315, 200, 24));
        _fps = new OptionButton { Position = new Vector2(50, 345), Size = new Vector2(500, 44) };
        _fps.AddItem("Neobmedzené", 0);
        _fps.AddItem("60 FPS", 1);
        _fps.AddItem("120 FPS", 2);
        _fps.AddItem("144 FPS", 3);
        _fps.ItemSelected += idx =>
        {
            FpsCap = idx switch { 1 => 60, 2 => 120, 3 => 144, _ => 0 };
            Engine.MaxFps = FpsCap;
            Save();
        };
        panel.AddChild(_fps);

        var close = new Button { Position = new Vector2(50, 405), Size = new Vector2(500, 44), Text = "ZAVRIEŤ [ESC]" };
        close.Pressed += () => Close();
        panel.AddChild(close);

        Load();
    }

    private static Label MkLabel(Control parent, string text, int size, Color color, Rect2 rect,
                                 HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var l = new Label
        {
            Text = text,
            Position = rect.Position,
            Size = rect.Size,
            HorizontalAlignment = align,
            VerticalAlignment = VerticalAlignment.Center,
        };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        parent.AddChild(l);
        return l;
    }

    private static HSlider Slider(Control parent, Rect2 rect, float min, float max, float step, float value)
    {
        var s = new HSlider
        {
            Position = rect.Position,
            Size = rect.Size,
            MinValue = min,
            MaxValue = max,
            Step = step,
            Value = value,
        };
        parent.AddChild(s);
        return s;
    }

    private void ApplyVolume(double v)
    {
        float db = v <= 0.001 ? -80f : Mathf.LinearToDb((float)v);
        AudioServer.SetBusVolumeDb(0, db);
        Save();
    }

    public void Toggle() { if (Open) Close(); else OpenPanel(); }

    public void OpenPanel()
    {
        Open = true;
        _root.Visible = true;
    }

    public void Close()
    {
        Open = false;
        _root.Visible = false;
    }

    private void Save()
    {
        var cfg = new ConfigFile();
        cfg.SetValue("audio", "volume", _vol?.Value ?? 0.8);
        cfg.SetValue("input", "sens", _sens?.Value ?? 1.0);
        cfg.SetValue("video", "fps", _fps?.Selected ?? 0);
        cfg.Save(CfgPath);
    }

    private void Load()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(CfgPath) == Error.Ok)
        {
            float vol = cfg.GetValue("audio", "volume", 0.8f).AsSingle();
            Sensitivity = cfg.GetValue("input", "sens", 1f).AsSingle();
            FpsCap = cfg.GetValue("video", "fps", 0).AsInt32() switch { 1 => 60, 2 => 120, 3 => 144, _ => 0 };
            if (_vol != null) _vol.Value = vol;
            if (_sens != null) _sens.Value = Sensitivity;
            if (_fps != null) _fps.Selected = cfg.GetValue("video", "fps", 0).AsInt32();
        }
        ApplyVolume(_vol?.Value ?? 0.8);
        Engine.MaxFps = FpsCap;
    }
}
