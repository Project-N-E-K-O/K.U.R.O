using Godot;

namespace Kuros.UI;

/// <summary>可点击的涂鸦按键；复用InteractionKeyHint绘制，Button继续管理点击、焦点及禁用。</summary>
[Tool, GlobalClass]
public partial class InteractionKeyButton : Button
{
    [Export] public string ActionName { get; set; } = "interact";
    [Export(PropertyHint.Range,"20,160,1")] public float KeySize { get; set; } = 64;
    [Export(PropertyHint.Range,"0,3,.1")] public float Roughness { get; set; } = .3f;
    [Export(PropertyHint.Range,KeyHintGlyph.StrokeRatioRange)] public float GlyphStrokeRatio { get; set; } = .045f;

    [ExportGroup("Normal")]
    [Export] public Color NormalPlateColor { get; set; } = new(.02f,.02f,.02f,1);
    [Export] public Color NormalGlyphColor { get; set; } = Colors.White;
    [ExportGroup("Hover")]
    [Export] public Color HoverPlateColor { get; set; } = new(.15f,.15f,.15f,1);
    [Export] public Color HoverGlyphColor { get; set; } = Colors.White;
    [ExportGroup("Pressed")]
    [Export] public Color PressedPlateColor { get; set; } = new(.9f,.9f,.9f,1);
    [Export] public Color PressedGlyphColor { get; set; } = Colors.Black;
    [ExportGroup("Hover Pressed")]
    [Export] public Color HoverPressedPlateColor { get; set; } = new(.75f,.75f,.75f,1);
    [Export] public Color HoverPressedGlyphColor { get; set; } = Colors.Black;
    [ExportGroup("Disabled")]
    [Export] public Color DisabledPlateColor { get; set; } = new(.2f,.2f,.2f,.35f);
    [Export] public Color DisabledGlyphColor { get; set; } = Colors.White;

    private InteractionKeyHint? _hint;
    public override void _Ready()
    {
        _hint=GetNode<InteractionKeyHint>("Content/KeyHintDisplay");
        _hint.MinimumSizeChanged+=UpdateMinimumSize;
        UpdateVisual();
    }
    public override Vector2 _GetMinimumSize() => new(Mathf.Max(KeySize,_hint?.ContentWidth ?? 0),
        Mathf.Max(KeySize,_hint?.ContentHeight ?? 0));
    public override void _Process(double delta) => UpdateVisual();
    private void UpdateVisual()
    {
        if(!GodotObject.IsInstanceValid(_hint)) return;
        if(_hint!.ActionName!=ActionName) _hint.ActionName=ActionName;
        if(_hint.KeySize!=KeySize) _hint.KeySize=KeySize;
        if(_hint.Roughness!=Roughness) _hint.Roughness=Roughness;
        if(_hint.GlyphStrokeRatio!=GlyphStrokeRatio) _hint.GlyphStrokeRatio=GlyphStrokeRatio;
        var colors=GetDrawMode() switch
        {
            DrawMode.Disabled => (DisabledPlateColor,DisabledGlyphColor),
            DrawMode.Pressed => (PressedPlateColor,PressedGlyphColor),
            DrawMode.HoverPressed => (HoverPressedPlateColor,HoverPressedGlyphColor),
            DrawMode.Hover => (HoverPlateColor,HoverGlyphColor),
            _ => (NormalPlateColor,NormalGlyphColor)
        };
        if(_hint.PlateColor!=colors.Item1) _hint.PlateColor=colors.Item1;
        if(_hint.GlyphColor!=colors.Item2) _hint.GlyphColor=colors.Item2;
    }
}
