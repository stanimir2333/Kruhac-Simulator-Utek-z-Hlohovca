using System;
using Godot;

namespace Kruhac;

/// <summary>
/// Pauza [Esc]: pokračovať, reštart, nastavenia, ukončiť hru.
/// Všetko postavené z Control uzlov v kóde (ako SettingsPanel).
/// </summary>
public partial class PauseMenu : CanvasLayer
{
    public bool Open => _root != null && _root.Visible;

    private Control _root;
    private Action _onResume, _onRestart, _onSettings, _onQuit;

    public void Init(Action onResume, Action onRestart, Action onSettings, Action onQuit)
    {
        _onResume = onResume;
        _onRestart = onRestart;
        _onSettings = onSettings;
        _onQuit = onQuit;
        Layer = 21;

        _root = new Control { Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);

        var bg = new ColorRect { Color = new Color(0.01f, 0.02f, 0.03f, 0.72f) };
        bg.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _root.AddChild(bg);

        var panel = new Panel { Position = new Vector2(540, 190), Size = new Vector2(520, 500) };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.06f, 0.09f, 0.97f),
            CornerRadiusTopLeft = 14, CornerRadiusTopRight = 14,
            CornerRadiusBottomLeft = 14, CornerRadiusBottomRight = 14,
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.45f, 0.62f, 0.85f, 0.7f),
        });
        _root.AddChild(panel);

        var title = new Label
        {
            Text = "PAUZA",
            Position = new Vector2(20, 18),
            Size = new Vector2(480, 54),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        title.AddThemeFontSizeOverride("font_size", 40);
        title.AddThemeColorOverride("font_color", new Color(0.8f, 0.9f, 1f));
        panel.AddChild(title);

        var sub = new Label
        {
            Text = "Esc = pokračovať",
            Position = new Vector2(20, 72),
            Size = new Vector2(480, 24),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        sub.AddThemeFontSizeOverride("font_size", 15);
        sub.AddThemeColorOverride("font_color", new Color(0.65f, 0.7f, 0.76f));
        panel.AddChild(sub);

        Button Mk(string text, float y, Action action)
        {
            var b = new Button
            {
                Text = text,
                Position = new Vector2(50, y),
                Size = new Vector2(420, 58),
            };
            b.AddThemeFontSizeOverride("font_size", 20);
            b.Pressed += () => action?.Invoke();
            panel.AddChild(b);
            return b;
        }

        Mk("POKRAČOVAŤ", 118, () => _onResume?.Invoke());
        Mk("REŠTART MISIE", 192, () => _onRestart?.Invoke());
        Mk("NASTAVENIA", 266, () => _onSettings?.Invoke());
        Mk("UKONČIŤ HRU", 340, () => _onQuit?.Invoke());

        var hint = new Label
        {
            Text = "Progress sa ukladá automaticky (misie, drift rekord, meno).",
            Position = new Vector2(20, 430),
            Size = new Vector2(480, 40),
            HorizontalAlignment = HorizontalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        hint.AddThemeFontSizeOverride("font_size", 13);
        hint.AddThemeColorOverride("font_color", new Color(0.6f, 0.66f, 0.72f));
        panel.AddChild(hint);
    }

    public void OpenMenu()
    {
        if (_root != null) _root.Visible = true;
    }

    public void Close()
    {
        if (_root != null) _root.Visible = false;
    }

    public void Toggle()
    {
        if (Open) Close(); else OpenMenu();
    }
}
