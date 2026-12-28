using Godot;

namespace Kuros.UI;

/// <summary>共用窗框只负责外观，窗口和桌面分别处理关闭与最小化。</summary>
[Tool]
public partial class DesktopAppFrame : Control
{
    [Export] public Texture2D AppIcon { get; set; } = null!;
    [Export] public string AppTitle { get; set; } = "";
    [Export] public Button MinimizeButton { get; private set; } = null!;
    [Export] public Button CloseButton { get; private set; } = null!;
    [Export] public Button FooterClose { get; private set; } = null!;

    public override void _Ready()
    {
        GetNode<TextureRect>("%Icon").Texture = AppIcon;
        GetNode<Label>("%Title").Text = AppTitle;
    }
}
