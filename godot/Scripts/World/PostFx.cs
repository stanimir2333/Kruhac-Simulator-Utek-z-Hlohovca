using Godot;

namespace Kruhac;

/// <summary>
/// Fullscreen post-processing nad 3D scénou (Shaders/postfx.gdshader) —
/// GTA IV filmový grade: desaturácia, kontrast, split toning, šum a vineta.
/// Vlastný CanvasLayer (5) je pod HUD (10), takže HUD ostáva ostrý a čistý.
/// </summary>
public partial class PostFx : CanvasLayer
{
    private ColorRect _rect;
    private ShaderMaterial _mat;
    private float _appliedQ = -1f;

    public override void _Ready()
    {
        Layer = 5;
        _mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://Shaders/postfx.gdshader") };
        _rect = new ColorRect
        {
            Name = "PostFxObraz",
            Color = Colors.White,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Material = _mat,
        };
        _rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_rect);
    }

    /// <summary>Kvalita 0..1: na slabých zariadeniach vypne šum a aberáciu,
    /// grade a vineta ostávajú (sú takmer zadarmo).</summary>
    public void SetQuality(float q)
    {
        q = Mathf.Clamp(q, 0f, 1f);
        if (Mathf.IsEqualApprox(q, _appliedQ)) return;
        _appliedQ = q;
        if (_mat == null) return;
        _mat.SetShaderParameter("grain", Mathf.Lerp(0.0f, 0.022f, q));
        _mat.SetShaderParameter("aberration", Mathf.Lerp(0.0f, 0.0012f, q));
        _mat.SetShaderParameter("vignette", Mathf.Lerp(0.22f, 0.30f, q));
        _mat.SetShaderParameter("sharpness", Mathf.Lerp(0.0f, 0.42f, q));
    }

    /// <summary>Hráč vypne/zapne filmový grade (F3 cyklus je na bloom, toto je zvlášť).</summary>
    public void SetGrade(float strength)
    {
        _mat?.SetShaderParameter("grade_strength", Mathf.Clamp(strength, 0f, 1f));
    }
}
