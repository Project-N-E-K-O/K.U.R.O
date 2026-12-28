using Godot;

/// <summary>只切换镜头，保留各测试页在编辑器中的摆放。</summary>
public partial class ShaderTestPages : OptionButton
{
    [Export] public Camera2D ViewCamera { get; set; } = null!;
    [Export] public Node2D FlashPage { get; set; } = null!;
    [Export] public InkScorchPreview ScorchPage { get; set; } = null!;
    [Export] public Node2D Original { get; set; } = null!;
    [Export] public Node2D? BrushPage { get; set; }

    public override void _Ready()
    {
        GetPopup().AddThemeFontSizeOverride("font_size", GetThemeFontSize("font_size"));
        AddItem("中村闪");
        AddItem("焦痕对比");
        AddItem("原测试");
        if (BrushPage != null) AddItem("干刷阴影");
        ItemSelected += ShowPage;
        ShowPage(Selected);
    }

    private void ShowPage(long index)
    {
        FlashPage.Visible = index == 0;
        if (BrushPage != null) BrushPage.Visible = index == 3;
        Node2D target = index switch { 0 => FlashPage, 1 => ScorchPage, 3 => BrushPage ?? Original, _ => Original };
        ViewCamera.GlobalPosition = target.GlobalPosition;
        if (target == ScorchPage) ScorchPage.Activate();
    }
}
