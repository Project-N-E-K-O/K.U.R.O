using Godot;

namespace Kuros.Scenes;

/// <summary>房间地面显示。Texture 配置普通地面，生成器只传入北侧是否为外墙。</summary>
[GlobalClass]
public partial class GridRoomFloorVisual : Sprite2D
{
    /// <summary>北侧存在外墙时使用的完整地面贴图；留空时保留普通地面。</summary>
    [Export] public Texture2D? NorthExteriorTexture { get; set; }

    public bool HasNorthExteriorWall { get; private set; }

    private Texture2D? _normalTexture;
    private bool _configured;

    /// <summary>只替换贴图，不修改地面的位置、缩放、偏移、居中或排序设置。</summary>
    public void ApplyNorthExterior(bool hasNorthExteriorWall)
    {
        if (!_configured)
        {
            _normalTexture = Texture;
            _configured = true;
        }
        HasNorthExteriorWall = hasNorthExteriorWall;
        Texture = hasNorthExteriorWall ? NorthExteriorTexture ?? _normalTexture : _normalTexture;
    }
}
