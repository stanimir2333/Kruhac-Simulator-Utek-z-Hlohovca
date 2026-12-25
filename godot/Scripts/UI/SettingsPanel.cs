using System;
using Godot;

namespace Kruhac;

/// <summary>
/// Nastavenia [Esc]: hlasitosť, citlivosť myši, hustota áut/chodcov,
/// kvalita grafiky, bloom, FPS strop. Ukladá sa do user://kruhac_settings.cfg.
/// Port zjednodušenej časti src/ui/settings.js (web rieši aj VRAM/rozšírenia;
/// Godot si ich drží sám).
/// </summary>
public partial class SettingsPanel : CanvasLayer
{
    public bool Open { get; private set; }
    public float Sensitivity { get; private set; } = 1f;
    public int FpsCap { get; private set; }

    private Control _root;
    private HSlider _vol, _sens, _traffic, _peds, _gfx, _dist;
    private Label _lblTraffic, _lblPed, _gfxSub, _lblDist, _distSub;
    private OptionButton _fps;
    private Button _bloom;
    private Action _cycleBloom, _onClose;
    private const string CfgPath = "user://kruhac_settings.cfg";

    public void Init(Action cycleBloom, Action onClose = null)
    {
        _cycleBloom = cycleBloom;
        _onClose = onClose;
        Layer = 22;
        _root = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        var bg = new ColorRect { Color = new Color(0.01f, 0.02f, 0.03f, 0.82f) };
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(bg);

        var panel = new Panel { Position = new Vector2(500, 55), Size = new Vector2(600, 790) };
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

        MkLabel(panel, "HLASITOSŤ", 17, Colors.White, new Rect2(50, 96, 200, 24));
        _vol = Slider(panel, new Rect2(50, 124, 500, 24), 0, 1, 0.01f, 0.8f);
        _vol.ValueChanged += ApplyVolume;

        MkLabel(panel, "CITLIVOSŤ MYŠI", 17, Colors.White, new Rect2(50, 158, 300, 24));
        _sens = Slider(panel, new Rect2(50, 186, 500, 24), 0.25f, 2.5f, 0.05f, 1f);
        _sens.ValueChanged += v => { Sensitivity = (float)v; Save(); };

        // ---------- hustota sveta + kvalita grafiky (GameConfig static polia) ----------
        _lblTraffic = MkLabel(panel, "", 17, Colors.White, new Rect2(50, 220, 500, 24));
        _traffic = Slider(panel, new Rect2(50, 248, 500, 24), 0f, 3f, 0.25f, GameConfig.TrafficDensity);
        _traffic.ValueChanged += v => { GameConfig.TrafficDensity = (float)v; TrafficLabel(); Save(); };
        TrafficLabel();

        _lblPed = MkLabel(panel, "", 17, Colors.White, new Rect2(50, 282, 500, 24));
        _peds = Slider(panel, new Rect2(50, 310, 500, 24), 0f, 3f, 0.25f, GameConfig.PedDensity);
        _peds.ValueChanged += v => { GameConfig.PedDensity = (float)v; PedLabel(); Save(); };
        PedLabel();

        MkLabel(panel, "KVALITA GRAFIKY", 17, Colors.White, new Rect2(50, 344, 300, 24));
        _gfx = Slider(panel, new Rect2(50, 372, 500, 24), 0f, 1f, 0.05f, GameConfig.GraphicsQuality);
        _gfxSub = MkLabel(panel, "", 14, new Color(0.65f, 0.8f, 0.95f), new Rect2(50, 399, 500, 40));
        _gfx.ValueChanged += v => { GameConfig.GraphicsQuality = (float)v; GfxLabel(); Save(); };
        GfxLabel();

        // ---------- doľah / hmla ----------
        _lblDist = MkLabel(panel, "", 17, Colors.White, new Rect2(50, 440, 500, 24));
        _dist = Slider(panel, new Rect2(50, 468, 500, 24),
            GameConfig.MinRenderDistance, GameConfig.MaxRenderDistance, 25f, GameConfig.RenderDistance);
        _distSub = MkLabel(panel, "", 14, new Color(0.65f, 0.8f, 0.95f), new Rect2(50, 495, 500, 40));
        _dist.ValueChanged += v => { GameConfig.RenderDistance = (float)v; DistLabel(); Save(); };
        DistLabel();

        _bloom = new Button { Position = new Vector2(50, 548), Size = new Vector2(500, 48), Text = "BLOOM: prepnúť (VYP → SLABÝ → JASNÝ)" };
        _bloom.Pressed += () => { _cycleBloom?.Invoke(); };
        panel.AddChild(_bloom);

        MkLabel(panel, "FPS STROP", 17, Colors.White, new Rect2(50, 611, 200, 24));
        _fps = new OptionButton { Position = new Vector2(50, 639), Size = new Vector2(500, 44) };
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

        var close = new Button { Position = new Vector2(50, 700), Size = new Vector2(500, 44), Text = "ZAVRIEŤ [ESC]" };
        close.Pressed += () => { Close(); _onClose?.Invoke(); };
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

    // ---------- popisky sliderov hustoty a kvality ----------
    private static string Pct(float v) => v <= 0.01f ? "VYP." : $"{Mathf.RoundToInt(v * 100f)} %";

    private void TrafficLabel() => _lblTraffic.Text = $"HUSTOTA AUT · {Pct(GameConfig.TrafficDensity)}";

    private void DistLabel()
    {
        _lblDist.Text = $"DOĽAH / HMLA · {GameConfig.RenderDistance:F0} m";
        _distSub.Text = $"nič sa nevykresľuje za {GameConfig.RenderDistance:F0} m · nižšie = plynulejšie na starých telefónoch";
    }

    private void PedLabel() => _lblPed.Text = $"HUSTOTA CHODCOV · {Pct(GameConfig.PedDensity)}";

    private void GfxLabel()
    {
        float q = GameConfig.GraphicsQuality;
        _gfxSub.Text = q < 0.2f ? "Najrýchlejšie: bez odrazov a hmly, bez SSAO, krátke tiene"
            : q < 0.25f ? "Veľmi nízka: krátke tiene, bez SSAO, odrazov a hmly"
            : q < 0.45f ? "Nízka: SSAO tienenie, bez SSR odrazov a volumetrickej hmly"
            : q < 0.55f ? "Stredná: SSR odrazy a objemová hmla, bez sondy odrazov"
            : q < 0.9f ? "Vysoká: SSIL osvetlenie, sonda odrazov, mäkké tiene do diaľky"
            : "Extrémna: SDFGI globálne osvetlenie, najdlhšie odrazy, SoftUltra tiene";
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
        cfg.SetValue("video", "quality", _gfx?.Value ?? 1.0);
        cfg.SetValue("game", "traffic", _traffic?.Value ?? 1.0);
        cfg.SetValue("game", "ped", _peds?.Value ?? 1.0);
        cfg.SetValue("video", "distance", _dist?.Value ?? GameConfig.DefaultRenderDistance);
        cfg.Save(CfgPath);
    }

    private void Load()
    {
        var cfg = new ConfigFile();
        if (cfg.Load(CfgPath) == Error.Ok)
        {
            float vol = cfg.GetValue("audio", "volume", 0.8f).AsSingle();
            Sensitivity = cfg.GetValue("input", "sens", 1f).AsSingle();
            int defFps = GameConfig.Mobile ? 1 : 0;
            FpsCap = cfg.GetValue("video", "fps", defFps).AsInt32() switch { 1 => 60, 2 => 120, 3 => 144, _ => 0 };
            GameConfig.TrafficDensity = Mathf.Clamp(cfg.GetValue("game", "traffic", 1f).AsSingle(), 0f, 3f);
            GameConfig.PedDensity = Mathf.Clamp(cfg.GetValue("game", "ped", 1f).AsSingle(), 0f, 3f);
            GameConfig.GraphicsQuality = Mathf.Clamp(cfg.GetValue("video", "quality", GameConfig.DefaultGraphicsQuality).AsSingle(), 0f, 1f);
            GameConfig.RenderDistance = Mathf.Clamp(cfg.GetValue("video", "distance", GameConfig.DefaultRenderDistance).AsSingle(),
                GameConfig.MinRenderDistance, GameConfig.MaxRenderDistance);
            if (_vol != null) _vol.Value = vol;
            if (_sens != null) _sens.Value = Sensitivity;
            if (_fps != null) _fps.Selected = cfg.GetValue("video", "fps", defFps).AsInt32();
            if (_traffic != null) _traffic.Value = GameConfig.TrafficDensity;
            if (_peds != null) _peds.Value = GameConfig.PedDensity;
            if (_gfx != null) _gfx.Value = GameConfig.GraphicsQuality;
            if (_dist != null) _dist.Value = GameConfig.RenderDistance;
            DistLabel();
        }
        else
        {
            // prvý štart: na telefóne hneď nízka kvalita a 60 FPS strop
            GameConfig.GraphicsQuality = GameConfig.DefaultGraphicsQuality;
            GameConfig.RenderDistance = GameConfig.DefaultRenderDistance;
            FpsCap = GameConfig.Mobile ? 60 : 0;
            if (_gfx != null) _gfx.Value = GameConfig.GraphicsQuality;
            if (_dist != null) _dist.Value = GameConfig.RenderDistance;
            GfxLabel();
            DistLabel();
        }
        ApplyVolume(_vol?.Value ?? 0.8);
        Engine.MaxFps = FpsCap;
    }
}
