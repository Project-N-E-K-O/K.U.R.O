using Godot;

namespace Kuros.UI;

/// <summary>单个按键提示。贴图键帽与镂空徽章共用字形和尺寸计算。</summary>
[Tool]
public partial class KeyHintBadge : Control
{
    public const int DefaultGlyphFillAlpha = 100;
    public string KeyText { get; private set; } = "";
    public bool IsMouseGlyph { get; private set; }
    private static Shader? _shapeShader, _cutoutShader;
    private static Font? _font;
    private KeyHintGlyph? _glyph;
    private Panel? _plate;
    private ShaderMaterial? _shapeMaterial, _composite;

    public static int GetMouseButton(string key) => key.Trim().ToLowerInvariant() switch
    {
        "鼠标左键" or "mouse left" or "left mouse button" or "lmb" => 1,
        "鼠标右键" or "mouse right" or "right mouse button" or "rmb" => 2,
        "鼠标中键" or "mouse middle" or "middle mouse button" or "mmb" => 3,
        _ => 0
    };

    public void Configure(string key, int fontSize, Color plateColor, float roughness = 1f,
        float glyphStrokeRatio = KeyHintGlyph.DefaultStrokeRatio, float keySize = 0,
        int glyphFillAlpha = DefaultGlyphFillAlpha, Color? glyphColor = null, StyleBoxTexture? plateStyle = null)
    {
        KeyText = key;
        MouseFilter = MouseFilterEnum.Ignore;
        _font ??= GD.Load<Font>("res://assets/fonts/NotoSansSC-VF.ttf");
        float height = keySize > 0 ? Mathf.Max(20, keySize) : Mathf.Max(20, fontSize * 1.65f);
        int glyphSize = Mathf.Max(10, Mathf.RoundToInt(height * .72f));
        int mouse = GetMouseButton(key); IsMouseGlyph = mouse != 0;
        float width = mouse != 0 ? height : Mathf.Max(height,
            _font.GetStringSize(key, HorizontalAlignment.Left, -1, glyphSize).X + height * .50f);
        CustomMinimumSize = Size = new Vector2(Mathf.Ceil(width), Mathf.Ceil(height));
        _glyph = new KeyHintGlyph { Name = "Glyph", Size = Size, PivotOffset = Size * .5f,
            MouseFilter = MouseFilterEnum.Ignore, KeyText = key, FontSize = glyphSize, GlyphFont = _font,
            MouseButtonIndex = mouse, GlyphStrokeRatio = glyphStrokeRatio };
        if (plateStyle != null)
        {
            _plate = new Panel { Name = "Plate", Size = Size, MouseFilter = MouseFilterEnum.Ignore, SelfModulate = plateColor };
            _plate.AddThemeStyleboxOverride("panel", plateStyle);
            AddChild(_plate);
            AddChild(_glyph);
            SetGlyphColor(glyphColor ?? Colors.Black);
            SetGlyphFillAlpha(glyphFillAlpha);
            return;
        }

        _shapeShader ??= GD.Load<Shader>("res://shaders/ui/key_badge_shape.gdshader");
        _cutoutShader ??= GD.Load<Shader>("res://shaders/ui/key_badge_cutout.gdshader");
        uint hash = 2166136261;
        foreach (char c in key) hash = (hash ^ c) * 16777619;
        var composite = new ShaderMaterial { Shader = _cutoutShader };
        _composite = composite;
        composite.SetShaderParameter("plate_color", plateColor);
        composite.SetShaderParameter("glyph_color", glyphColor ?? Colors.Black);
        composite.SetShaderParameter("glyph_fill_alpha", Mathf.Clamp(glyphFillAlpha, 0, 255) / 255f);
        composite.SetShaderParameter("badge_size", Size);
        composite.SetShaderParameter("roughness", roughness);
        composite.SetShaderParameter("seed", (hash % 997) * .01f);
        var group = new CanvasGroup { Name = "Cutout", Material = composite, FitMargin = 2, ClearMargin = 2 };
        AddChild(group);
        var shapeMaterial = new ShaderMaterial { Shader = _shapeShader };
        _shapeMaterial = shapeMaterial;
        shapeMaterial.SetShaderParameter("badge_size", Size);
        shapeMaterial.SetShaderParameter("roughness", roughness);
        shapeMaterial.SetShaderParameter("seed", (hash % 997) * .01f);
        group.AddChild(new ColorRect { Name = "Plate", Size = Size, Material = shapeMaterial, MouseFilter = MouseFilterEnum.Ignore });
        _glyph.Rotation = Mathf.DegToRad((hash % 5) - 2f);
        group.AddChild(_glyph);
    }

    public void SetGlyphStrokeRatio(float ratio)
    {
        if (_glyph == null) return;
        _glyph.GlyphStrokeRatio = ratio;
        _glyph.QueueRedraw();
    }

    public void SetRoughness(float roughness)
    {
        _shapeMaterial?.SetShaderParameter("roughness", roughness);
        _composite?.SetShaderParameter("roughness", roughness);
    }
    public void SetPlateColor(Color color)
    {
        if (_plate != null) _plate.SelfModulate = color;
        else _composite?.SetShaderParameter("plate_color", color);
    }
    public void SetGlyphFillAlpha(int alpha)
    {
        float opacity = Mathf.Clamp(alpha, 0, 255) / 255f;
        if (_plate != null) _glyph!.SelfModulate = new Color(1, 1, 1, opacity);
        else _composite?.SetShaderParameter("glyph_fill_alpha", opacity);
    }
    public void SetGlyphColor(Color color)
    {
        if (_plate == null) _composite?.SetShaderParameter("glyph_color", color);
        else
        {
            _glyph!.Ink = color;
            _glyph.QueueRedraw();
        }
    }
}
