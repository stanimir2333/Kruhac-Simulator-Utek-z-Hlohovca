using System;
using Godot;

namespace Kruhac;

/// <summary>
/// Slovenské HUD: rýchlosť, prevod, otáčky, teplota, stres, palivo, drift,
/// misia, rádio, Peter, toasty, cheat hlášky, ovládanie a štart menu.
/// Postavené celé z Control uzlov v kóde (žiadny .tscn).
/// </summary>
public partial class Hud : CanvasLayer
{
    public Minimap Minimap;
    public Minimap BigMap;

    /// <summary>Multiplayer z menu: meno hráča → hostovanie / pripojenie kódom.</summary>
    public Action<string> HostRequested;
    public Action<string, string> JoinRequested;

    private Control _root;
    private Control _menu;
    private Control _dash;
    private Panel _radioPanel;
    private LineEdit _nameEdit, _codeEdit;
    private Label _mpStatus, _mpInfo;
    private Panel _mpInfoPanel;
    private Panel _missionPanel;
    private Panel _peterPanel;
    private Panel _toastPanel;
    private Panel _cheatPanel;
    private Panel _weaponPanel;
    private Panel _replayPanel;
    private Label _speed, _gear, _missionName, _missionStat, _radio, _toast, _peterText;
    private Label _drift, _cheatName, _hint, _startBlink;
    private Label _wanted, _replayList;
    private Label _weapon, _ammo, _crosshair;
    private ProgressBar _rpm, _temp, _stress, _fuel, _missionBar;
    private float _toastT, _peterT, _cheatT, _blink;

    // GTA IV HUD: špinavobiela, jantárová a šedá na tmavých paneloch
    private static readonly Color Ink = new(0.92f, 0.92f, 0.90f);
    private static readonly Color Orange = new(0.96f, 0.64f, 0.22f);
    private static readonly Color Dim = new(0.66f, 0.66f, 0.64f);
    private static readonly Color PanelBg = new(0.02f, 0.022f, 0.025f, 0.62f);

    public override void _Ready()
    {
        Layer = 10;
    }

    public void Build()
    {
        _root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        // ---------- misia ----------
        _missionPanel = MkPanel(_root, new Rect2(24, 24, 500, 118), PanelBg);
        _missionName = MkLabel(_missionPanel, "MISIA", 22, Orange, new Rect2(16, 8, 470, 30));
        _missionStat = MkLabel(_missionPanel, "", 17, Ink, new Rect2(16, 40, 470, 26));
        _missionBar = MkBar(_missionPanel, new Rect2(16, 78, 468, 14), Orange);
        _missionPanel.Visible = false;
        _wanted = MkLabel(_missionPanel, "", 22, new Color(1f, 0.35f, 0.3f), new Rect2(470, 6, 20, 30), HorizontalAlignment.Right);
        // zoznam misií pre replay v mape [M] (čísla 1–0)
        var replayPanel = MkPanel(_root, new Rect2(24, 150, 560, 330), new Color(0.02f, 0.04f, 0.07f, 0.88f));
        _replayList = MkLabel(replayPanel, "", 15, Ink, new Rect2(14, 10, 534, 310));
        replayPanel.Name = "ReplayPanel";
        replayPanel.Visible = false;
        _replayPanel = replayPanel;

        // ---------- dashboard (vpravo dole; radar je vľavo dole ako v GTA IV) ----------
        var dash = MkPanel(_root, new Rect2(1112, 648, 438, 236), new Color(0.02f, 0.022f, 0.025f, 0.58f));
        _dash = dash;
        _speed = MkLabel(dash, "0", 96, Ink, new Rect2(18, 4, 250, 112));
        MkLabel(dash, "km/h", 20, Dim, new Rect2(272, 78, 80, 30));
        _gear = MkLabel(dash, "1", 64, Orange, new Rect2(360, 10, 60, 80));
        MkLabel(dash, "OTÁČKY", 13, Dim, new Rect2(18, 112, 80, 18));
        _rpm = MkBar(dash, new Rect2(96, 116, 324, 14), new Color(1f, 0.32f, 0.2f));
        MkLabel(dash, "TEPLOTA", 13, Dim, new Rect2(18, 144, 80, 18));
        _temp = MkBar(dash, new Rect2(96, 148, 324, 10), new Color(1f, 0.52f, 0.1f));
        MkLabel(dash, "STRES", 13, Dim, new Rect2(18, 166, 80, 18));
        _stress = MkBar(dash, new Rect2(96, 170, 324, 10), new Color(0.75f, 0.3f, 0.85f));
        MkLabel(dash, "PALIVO", 13, Dim, new Rect2(18, 188, 80, 18));
        _fuel = MkBar(dash, new Rect2(96, 192, 324, 10), new Color(0.35f, 0.85f, 0.4f));
        _drift = MkLabel(dash, "DRIFT 0", 22, new Color(0.5f, 0.95f, 1f), new Rect2(205, 208, 225, 26));

        // ---------- rádio ----------
        var radioPanel = MkPanel(_root, new Rect2(1160, 24, 416, 62), PanelBg);
        _radioPanel = radioPanel;
        _radio = MkLabel(radioPanel, "RÁDIO HLOHOVEC", 18, Ink, new Rect2(14, 6, 390, 30));
        MkLabel(radioPanel, "Q / E stanica · X mute", 12, Dim, new Rect2(14, 34, 390, 20));

        // ---------- zbraň (pešo) ----------
        var weaponPanel = MkPanel(_root, new Rect2(1160, 94, 416, 48), PanelBg);
        _weapon = MkLabel(weaponPanel, "", 20, Orange, new Rect2(14, 2, 240, 26));
        _ammo = MkLabel(weaponPanel, "", 18, Ink, new Rect2(250, 2, 150, 26), HorizontalAlignment.Right);
        MkLabel(weaponPanel, "1–5 zbraň · R prebiť · klik strieľať", 11, Dim, new Rect2(14, 26, 390, 18));
        weaponPanel.Visible = false;
        _weaponPanel = weaponPanel;

        _crosshair = MkLabel(_root, "+", 30, new Color(0.95f, 0.98f, 0.95f, 0.9f),
            new Rect2(780, 420, 40, 40), HorizontalAlignment.Center);
        _crosshair.Visible = false;

        // ---------- multiplayer info (kód miestnosti + hráči) ----------
        _mpInfoPanel = MkPanel(_root, new Rect2(1160, 150, 416, 34), new Color(0.03f, 0.09f, 0.05f, 0.78f));
        _mpInfo = MkLabel(_mpInfoPanel, "", 14, new Color(0.78f, 1f, 0.82f), new Rect2(10, 2, 396, 30), HorizontalAlignment.Center);
        _mpInfo.ClipText = true;
        _mpInfoPanel.Visible = false;

        // ---------- minimapa ----------
        Minimap = new Minimap { Position = new Vector2(24, 648), Size = new Vector2(228, 228) };
        _root.AddChild(Minimap);

        BigMap = new Minimap
        {
            Position = new Vector2(250, 55),
            Size = new Vector2(1100, 790),
            BigMode = true,
            Visible = false,
        };
        _root.AddChild(BigMap);

        // ---------- Peter / toast / cheat ----------
        _peterPanel = MkPanel(_root, new Rect2(370, 556, 860, 112), new Color(0.045f, 0.035f, 0.020f, 0.78f));
        _peterText = MkLabel(_peterPanel, "", 18, new Color(1f, 0.9f, 0.7f), new Rect2(18, 8, 824, 96));
        _peterText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _peterText.VerticalAlignment = VerticalAlignment.Center;
        _peterPanel.Visible = false;

        _toastPanel = MkPanel(_root, new Rect2(540, 160, 520, 58), new Color(0.02f, 0.022f, 0.025f, 0.80f));
        _toast = MkLabel(_toastPanel, "", 18, Ink, new Rect2(10, 4, 500, 50), HorizontalAlignment.Center);
        _toastPanel.Visible = false;

        _cheatPanel = MkPanel(_root, new Rect2(540, 84, 520, 52), new Color(0.12f, 0.08f, 0.01f, 0.9f));
        _cheatName = MkLabel(_cheatPanel, "", 26, Orange, new Rect2(10, 4, 500, 44), HorizontalAlignment.Center);
        _cheatPanel.Visible = false;

        _hint = MkLabel(_root, "W/S/A/D jazda · SPACE ručná · T turbo · H klaksón · F Peter · Q/E rádio · X mute · R restart · M mapa · F3 bloom · ESC pauza",
            13, Dim, new Rect2(24, 880, 1060, 18), HorizontalAlignment.Center);
        _hint.Modulate = new Color(1, 1, 1, 0.75f);

        BuildMenu();
    }

    private void BuildMenu()
    {
        _menu = new Control();
        _menu.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(_menu);

        var bg = new ColorRect
        {
            Color = new Color(0.015f, 0.025f, 0.045f, 0.94f),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _menu.AddChild(bg);

        MkLabel(_menu, "KRUHÁČ SIMULATOR", 76, Ink, new Rect2(0, 140, 1600, 100), HorizontalAlignment.Center);
        MkLabel(_menu, "ÚTEK Z HLOHOVCA", 34, Orange, new Rect2(0, 244, 1600, 50), HorizontalAlignment.Center);
        MkLabel(_menu, "HLOHOVEC · SLOVENSKO · 1:1 OSM DÁTA", 16, Dim, new Rect2(0, 300, 1600, 30), HorizontalAlignment.Center);

                MkLabel(_menu,
            "W / S / A / D  alebo šípky  —  plyn, brzda, riadenie\n" +
            "SPACE ručná brzda   ·   T turbo   ·   H klaksón (uvoľní stres)\n" +
            "F Peter / zadanie misie   ·   Q / E rádio   ·   X mute\n" +
            "R restart   ·   M mapa   ·   F3 bloom   ·   ESC pauza\n" +
            "Cheaty sa píšu za jazdy: NOCLIP · WARPZAMOK · WARPURBANEK\n" +
            "WARPBRIDGE · WARPSTATION · WARPPETER · FIXCAR · TURBO",
            16, Ink, new Rect2(0, 338, 1600, 210), HorizontalAlignment.Center);

        // ---------- multiplayer: meno + host / join na 4-znakový kód ----------
        var mp = MkPanel(_menu, new Rect2(470, 558, 660, 190), new Color(0.04f, 0.07f, 0.11f, 0.92f));
        mp.MouseFilter = Control.MouseFilterEnum.Stop;
        MkLabel(mp, "MULTIPLAYER · P2P · 4-ZNAKOVÝ KÓD MIESTNOSTI", 16, Orange,
            new Rect2(20, 8, 620, 26), HorizontalAlignment.Center);
        MkLabel(mp, "MENO", 14, Dim, new Rect2(20, 40, 60, 34));
        _nameEdit = new LineEdit
        {
            Position = new Vector2(86, 40),
            Size = new Vector2(554, 34),
            MaxLength = 14,
            PlaceholderText = "Tvoje meno (ukážu ostatným hráčom)",
        };
        _nameEdit.AddThemeFontSizeOverride("font_size", 16);
        _nameEdit.TextSubmitted += _ => _nameEdit.ReleaseFocus();
        mp.AddChild(_nameEdit);

        var hostBtn = new Button
        {
            Text = "HOSTOVAŤ HRU",
            Position = new Vector2(20, 88),
            Size = new Vector2(250, 42),
            FocusMode = Control.FocusModeEnum.None,
        };
        hostBtn.AddThemeFontSizeOverride("font_size", 16);
        hostBtn.Pressed += () =>
        {
            _nameEdit.ReleaseFocus();
            _codeEdit.ReleaseFocus();
            HostRequested?.Invoke(_nameEdit.Text);
        };
        mp.AddChild(hostBtn);

        _codeEdit = new LineEdit
        {
            Position = new Vector2(286, 88),
            Size = new Vector2(130, 42),
            MaxLength = 4,
            Alignment = HorizontalAlignment.Center,
            PlaceholderText = "KÓD",
        };
        _codeEdit.AddThemeFontSizeOverride("font_size", 22);
        _codeEdit.TextChanged += txt =>
        {
            string up = txt.ToUpperInvariant();
            if (up != txt) { _codeEdit.Text = up; _codeEdit.CaretColumn = up.Length; }
        };
        _codeEdit.TextSubmitted += _ =>
        {
            _codeEdit.ReleaseFocus();
            JoinRequested?.Invoke(_nameEdit.Text, _codeEdit.Text);
        };
        mp.AddChild(_codeEdit);

        var joinBtn = new Button
        {
            Text = "PRIPOJIŤ SA",
            Position = new Vector2(430, 88),
            Size = new Vector2(210, 42),
            FocusMode = Control.FocusModeEnum.None,
        };
        joinBtn.AddThemeFontSizeOverride("font_size", 16);
        joinBtn.Pressed += () =>
        {
            _nameEdit.ReleaseFocus();
            _codeEdit.ReleaseFocus();
            JoinRequested?.Invoke(_nameEdit.Text, _codeEdit.Text);
        };
        mp.AddChild(joinBtn);

        _mpStatus = MkLabel(mp, "Hostuj hru a pošli 4-znakový kód, alebo sa pripoj kódom kamaráta.", 14, Dim,
            new Rect2(20, 138, 620, 40), HorizontalAlignment.Center);
        _mpStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;

        _startBlink = MkLabel(_menu, "STLAČ ENTER = ŠTART (SINGLEPLAYER)", 26, new Color(0.55f, 0.95f, 0.45f),
            new Rect2(0, 766, 1600, 50), HorizontalAlignment.Center);

        MkLabel(_menu, "GODOT 4 · .NET / C# PORT", 13, Dim, new Rect2(0, 846, 1600, 24), HorizontalAlignment.Center);
    }

    /// <summary>Stav multiplayer riadku v menu (info / chyba).</summary>
    public void SetMpStatus(string text, bool error = false)
    {
        if (_mpStatus == null) return;
        _mpStatus.Text = text ?? "";
        _mpStatus.AddThemeColorOverride("font_color", error ? new Color(1f, 0.45f, 0.38f) : Ink);
    }

    /// <summary>Panel v hre: kód miestnosti + zoznam hráčov. on=false ho skryje.</summary>
    public void SetNetInfo(bool on, string text)
    {
        if (_mpInfoPanel == null) return;
        _mpInfoPanel.Visible = on;
        if (_mpInfo != null) _mpInfo.Text = text ?? "";
    }

    /// <summary>Predvyplní meno hráča (CLI --mp-name / uložené meno).</summary>
    public void SetPlayerName(string name)
    {
        if (_nameEdit != null && !string.IsNullOrEmpty(name)) _nameEdit.Text = name;
    }

    /// <summary>Mobilná dotyková obrazovka: posunie HUD panely mimo joysticku
    /// a tlačidiel TouchControls (rovnaké súradnice 1600×900). Joystick je
    /// vľavo dole, akčné tlačidlá vpravo dole, lišta hore vpravo a ŠTART
    /// hore vľavo — HUD sa im vyhne, aby sa nič neprekrývalo.</summary>
    public void ApplyTouchLayout(bool touch)
    {
        if (_hint != null) _hint.Visible = !touch;
        if (_dash == null || Minimap == null) return;
        if (touch)
        {
            Minimap.Position = new Vector2(24, 80);
            Minimap.Size = new Vector2(180, 180);
            _missionPanel.Position = new Vector2(230, 12);
            _dash.Position = new Vector2(390, 656);
            if (_radioPanel != null) _radioPanel.Position = new Vector2(1160, 76);
            if (_weaponPanel != null) _weaponPanel.Position = new Vector2(1160, 142);
            if (_mpInfoPanel != null) _mpInfoPanel.Position = new Vector2(1160, 190);
            if (_cheatPanel != null) _cheatPanel.Position = new Vector2(540, 140);
            if (_toastPanel != null) _toastPanel.Position = new Vector2(540, 200);
            if (_peterPanel != null) _peterPanel.Position = new Vector2(360, 536);
            if (_replayPanel != null) _replayPanel.Position = new Vector2(24, 272);
        }
        else
        {
            Minimap.Position = new Vector2(24, 648);
            Minimap.Size = new Vector2(228, 228);
            _missionPanel.Position = new Vector2(24, 24);
            _dash.Position = new Vector2(1112, 648);
            if (_radioPanel != null) _radioPanel.Position = new Vector2(1160, 24);
            if (_weaponPanel != null) _weaponPanel.Position = new Vector2(1160, 94);
            if (_mpInfoPanel != null) _mpInfoPanel.Position = new Vector2(1160, 150);
            if (_cheatPanel != null) _cheatPanel.Position = new Vector2(540, 84);
            if (_toastPanel != null) _toastPanel.Position = new Vector2(540, 160);
            if (_peterPanel != null) _peterPanel.Position = new Vector2(370, 556);
            if (_replayPanel != null) _replayPanel.Position = new Vector2(24, 150);
        }
        if (BigMap != null && !touch)
        {
            BigMap.Position = new Vector2(250, 55);
            BigMap.Size = new Vector2(1100, 790);
        }
        else if (BigMap != null)
        {
            // veľká mapa na dotykovej obrazovke: menšia, aby vľavo ostal
            // radar a hore lišta s MAPA tlačidlom
            BigMap.Position = new Vector2(250, 72);
            BigMap.Size = new Vector2(1100, 760);
        }
    }

    public bool MenuVisible => _menu != null && _menu.Visible;
    public void ShowMenu(bool on) { if (_menu != null) _menu.Visible = on; }

    public bool BigMapVisible => BigMap != null && BigMap.Visible;
    public void ToggleBigMap() { if (BigMap != null) BigMap.Visible = !BigMap.Visible; }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        _blink += dt;
        if (_startBlink != null)
            _startBlink.Modulate = new Color(1, 1, 1, 0.55f + 0.45f * Mathf.Sin(_blink * 3f));
        Decay(ref _toastT, dt, _toastPanel);
        Decay(ref _peterT, dt, _peterPanel);
        Decay(ref _cheatT, dt, _cheatPanel);
    }

    private static void Decay(ref float t, float dt, Control panel)
    {
        if (t <= 0) return;
        t -= dt;
        if (t <= 0 && panel != null) panel.Visible = false;
    }

    public void UpdateHud(float dt, PlayerVehicle p, MissionSystem ms, RadioSystem radio)
    {
        _speed.Text = $"{p.Kmh:F0}";
        _gear.Text = p.Speed < -0.5f ? "R" : p.Gear.ToString();
        _rpm.Value = Mathf.Clamp(p.Rpm / p.Engine.TachoMax, 0, 1);
        _temp.Value = p.Temp;
        _stress.Value = p.Stress;
        _fuel.Value = p.Fuel;
        _drift.Text = DriftText(p);
        _drift.Modulate = p.Drifting ? new Color(0.5f, 1f, 1f) : new Color(0.5f, 0.95f, 1f, 0.7f);

        if (radio != null) _radio.Text = radio.DisplayName;

        if (ms != null && ms.Active >= 0)
        {
            _missionPanel.Visible = true;
            var m = ms.Missions[ms.Active];
            _missionName.Text = m.Name;
            _missionStat.Text = ms.StatLine;
            _missionBar.Value = ms.Progress;
        }
        else _missionPanel.Visible = false;
    }

    /// <summary>Kampaňový variant HUD: rovnaké dáta ako starý MissionSystem +
    /// hviezdičky polície a zoznam misií na replay v mape [M].</summary>
    public void UpdateHudCampaign(float dt, PlayerVehicle p, MissionManager campaign, RadioSystem radio)
    {
        _speed.Text = $"{p.Kmh:F0}";
        _gear.Text = p.Speed < -0.5f ? "R" : p.Gear.ToString();
        _rpm.Value = Mathf.Clamp(p.Rpm / p.Engine.TachoMax, 0, 1);
        _temp.Value = p.Temp;
        _stress.Value = p.Stress;
        _fuel.Value = p.Fuel;
        _drift.Text = DriftText(p);
        _drift.Modulate = p.Drifting ? new Color(0.5f, 1f, 1f) : new Color(0.5f, 0.95f, 1f, 0.7f);
        if (radio != null) _radio.Text = radio.DisplayName;

        if (campaign != null && campaign.Active >= 0)
        {
            _missionPanel.Visible = true;
            var m = campaign.Missions[campaign.Active];
            _missionName.Text = m.Name;
            _missionStat.Text = campaign.StatLine;
            _missionBar.Value = campaign.Progress;
            _wanted.Text = campaign.WantedStars > 0
                ? new string('★', campaign.WantedStars) : "";
        }
        else
        {
            _missionPanel.Visible = false;
            if (_wanted != null) _wanted.Text = "";
        }
    }

    private static string DriftText(PlayerVehicle p)
    {
        if (p.DriftPending > 0) return $"DRIFT {p.DriftPending:F0} ×{p.DriftMult:F1}";
        float rec = Mathf.Max(ProgressSave.BestDrift, p.DriftBanked);
        return rec > 0.5f ? $"DRIFT {p.DriftBanked:F0} · R {rec:F0}" : $"DRIFT {p.DriftBanked:F0}";
    }

    /// <summary>Obnoví text replay zoznamu (v mape [M], kľúče 1–0).</summary>
    public void RefreshReplayList(MissionManager campaign)
    {
        if (_replayList == null || campaign == null) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("KAMPAŇ · REPLAY MISIÍ (stlač číslo)");
        for (int i = 0; i < 10; i++)
        {
            string key = i == 9 ? "0" : (i + 1).ToString();
            string state = campaign.Active == i ? "▶ BEŽÍ" : campaign.Completed[i] ? "✓ SPLNENÁ" : "·";
            sb.AppendLine($"[{key}] {campaign.Missions[i].Name}  {state}");
        }
        if (campaign.FreeRoamUnlocked) sb.AppendLine("VOĽNÁ JAZDA ODOMKNUTÁ");
        _replayList.Text = sb.ToString();
    }

    public void SetReplayPanel(bool on, MissionManager campaign)
    {
        if (_replayPanel != null) _replayPanel.Visible = on;
        if (on) RefreshReplayList(campaign);
    }

    public void Toast(string msg, float sec = 2.6f)
    {
        if (_toast == null) return;
        _toast.Text = msg;
        _toastT = sec;
        _toastPanel.Visible = true;
    }

    public void PeterSay(string msg, float sec = 6f)
    {
        if (_peterText == null) return;
        _peterText.Text = msg;
        _peterT = sec;
        _peterPanel.Visible = true;
    }

    public void CheatToast(string name)
    {        if (_cheatName == null) return;
        _cheatName.Text = name;
        _cheatT = 2.2f;
        _cheatPanel.Visible = true;
        _cheatPanel.Scale = new Vector2(0.85f, 0.85f);
        var tw = CreateTween();
        tw.TweenProperty(_cheatPanel, "scale", Vector2.One, 0.18f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }

    public void SetWeapon(string name, int mag, int reserve)
    {
        if (_weaponPanel == null) return;
        bool on = !string.IsNullOrEmpty(name);
        _weaponPanel.Visible = on;
        if (!on) return;
        _weapon.Text = name;
        _ammo.Text = $"{mag} / {reserve}";
        _ammo.Modulate = mag == 0 ? new Color(1f, 0.35f, 0.3f) : Colors.White;
    }

    public void SetCrosshair(bool on) { if (_crosshair != null) _crosshair.Visible = on; }

    // ---------- stavitelia ----------
    private static Panel MkPanel(Control parent, Rect2 rect, Color bg)
    {
        var p = new Panel
        {
            Position = rect.Position,
            Size = rect.Size,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        var sb = new StyleBoxFlat
        {
            BgColor = bg,
            CornerRadiusTopLeft = 2,
            CornerRadiusTopRight = 2,
            CornerRadiusBottomLeft = 2,
            CornerRadiusBottomRight = 2,
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            BorderColor = new Color(1, 1, 1, 0.07f),
        };
        p.AddThemeStyleboxOverride("panel", sb);
        parent.AddChild(p);
        return p;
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
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        l.AddThemeFontSizeOverride("font_size", size);
        l.AddThemeColorOverride("font_color", color);
        l.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.9f));
        l.AddThemeConstantOverride("outline_size", size >= 30 ? 8 : 4);
        parent.AddChild(l);
        return l;
    }

    private static ProgressBar MkBar(Control parent, Rect2 rect, Color fill)
    {
        var b = new ProgressBar
        {
            Position = rect.Position,
            Size = rect.Size,
            MaxValue = 1,
            Value = 0,
            ShowPercentage = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        b.AddThemeStyleboxOverride("background", new StyleBoxFlat
        {
            BgColor = new Color(0.02f, 0.03f, 0.04f, 0.9f),
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
        });
        b.AddThemeStyleboxOverride("fill", new StyleBoxFlat
        {
            BgColor = fill,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
        });
        parent.AddChild(b);
        return b;
    }
}
