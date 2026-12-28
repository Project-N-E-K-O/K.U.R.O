using Godot;

namespace Kuros.Fx;

/// <summary>放在灯芯处。灯具只声明光照，不更改父节点的材质、碰撞或交互。</summary>
[GlobalClass]
public partial class AmbientLightEmitter2D : Marker2D
{
    internal const string Group = "ambient_light_emitters";
    [Export(PropertyHint.Range, "0,3000,1,or_greater")] public float Radius { get; set; } = 500;
    [Export(PropertyHint.Range, "0.1,4,0.01")] public float DepthRatio { get; set; } = 1;
    [Export(PropertyHint.Range, "0,1.5,0.01")] public float Intensity { get; set; } = 1;
    [Export(PropertyHint.Range, "0,1,0.01")] public float Softness { get; set; } = 1;
    [Export] public Color Color { get; set; } = new(1, .71f, .32f, .23f);
    /// <summary>可移动灯具使用实时灯位，固定灯具合并到房间光图。</summary>
    [Export] public bool Dynamic
    {
        get => _dynamic;
        set
        {
            if (_dynamic == value) return;
            _dynamic = value;
            if (!IsInsideTree()) return;
            SetNotifyTransform(!value);
            NotifyLayout();
        }
    }
    private bool _dynamic;

    public override void _EnterTree()
    {
        AddToGroup(Group);
        SetNotifyTransform(!Dynamic);
        NotifyLayout();
    }

    public override void _ExitTree()
    {
        NotifyLayout();
        RemoveFromGroup(Group);
    }

    public override void _Notification(int what)
    {
        if (!Dynamic && what == NotificationTransformChanged && IsInsideTree()) NotifyLayout();
    }

    private void NotifyLayout()
    {
        foreach (var node in GetTree().GetNodesInGroup(AmbientLighting2D.Group))
            if (node is AmbientLighting2D lighting && lighting.GetParent().IsAncestorOf(this))
                lighting.InvalidateLayout();
    }

    // Sprite2D 的翻转只改变绘制，不改变其子节点的 Transform。
    internal Transform2D LightTransform
    {
        get
        {
            if (GetParent() is not Sprite2D sprite || (!sprite.FlipH && !sprite.FlipV)) return GlobalTransform;
            var flip = new Vector2(sprite.FlipH ? -1 : 1, sprite.FlipV ? -1 : 1);
            return sprite.GlobalTransform * Transform.Scaled(flip);
        }
    }

    internal float Brightness(Node root)
    {
        if (!IsVisibleInTree() || Radius <= 0) return 0;
        float alpha = 1;
        // 内墙靠近角色时会淡化，灯光跟随实际绘制层级的透明度。
        for (CanvasItem? item = this; item != null && item != root; item = item.GetParent() as CanvasItem)
        {
            if (item.IsQueuedForDeletion()) return 0;
            alpha *= item.Modulate.A;
        }
        return Mathf.Clamp(Intensity * alpha, 0, 1.5f);
    }
}
