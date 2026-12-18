using Godot;

namespace Kuros.Fx;

/// <summary>特效实例首次接触墙面或换面时接收通知。可放在特效根节点或其子节点。</summary>
public interface IWallContactEffect
{
    void SetWallSide(Side side);
}

/// <summary>按墙面选择材质和绘制节点的局部偏移。未收到墙面通知的实例保持原样。</summary>
[GlobalClass]
public partial class WallContactVisual : Node, IWallContactEffect
{
    [Export] public CanvasItem? Target { get; set; }
    [Export] public Material? TopMaterial { get => _top; set => Assign(Side.Top, ref _top, value); }
    [Export] public Material? BottomMaterial { get => _bottom; set => Assign(Side.Bottom, ref _bottom, value); }
    [Export] public Material? LeftMaterial { get => _left; set => Assign(Side.Left, ref _left, value); }
    [Export] public Material? RightMaterial { get => _right; set => Assign(Side.Right, ref _right, value); }

    [ExportGroup("Wall Offsets")]
    /// <summary>相对 Target 原始位置，使用其父节点的局部坐标。正 X 向右，正 Y 向下。</summary>
    [Export] public Vector2 TopOffset { get => _topOffset; set => AssignOffset(Side.Top, ref _topOffset, value); }
    [Export] public Vector2 BottomOffset { get => _bottomOffset; set => AssignOffset(Side.Bottom, ref _bottomOffset, value); }
    [Export] public Vector2 LeftOffset { get => _leftOffset; set => AssignOffset(Side.Left, ref _leftOffset, value); }
    [Export] public Vector2 RightOffset { get => _rightOffset; set => AssignOffset(Side.Right, ref _rightOffset, value); }

    private Material? _original, _top, _bottom, _left, _right;
    private Vector2 _originalPosition, _topOffset, _bottomOffset, _leftOffset, _rightOffset;
    private Side? _activeSide;

    private void Assign(Side side, ref Material? slot, Material? value)
    {
        slot = value;
        if (_activeSide == side && IsInstanceValid(Target)) Target!.Material = value ?? _original;
    }

    private void AssignOffset(Side side, ref Vector2 slot, Vector2 value)
    {
        slot = value;
        if (_activeSide == side && IsInstanceValid(Target)) ApplyOffset(value);
    }

    private void ApplyOffset(Vector2 offset)
    {
        // 根节点由空气墙固定在接触点，绘制节点每次都从原始位置计算，避免换墙后累计。
        var position = _originalPosition + offset;
        if (Target is Node2D node) node.Position = position;
        else if (Target is Control control) control.Position = position;
    }

    public override void _Ready()
    {
        if (!IsInstanceValid(Target)) return;
        _original = Target!.Material;
        _originalPosition = Target switch
        {
            Node2D node => node.Position,
            Control control => control.Position,
            _ => Vector2.Zero
        };
    }

    public void SetWallSide(Side side)
    {
        if (!IsInstanceValid(Target) || Target!.IsQueuedForDeletion()) return;
        _activeSide = side;
        var (selected, offset) = side switch
        {
            Side.Top => (TopMaterial, TopOffset),
            Side.Bottom => (BottomMaterial, BottomOffset),
            Side.Left => (LeftMaterial, LeftOffset),
            Side.Right => (RightMaterial, RightOffset),
            _ => (null, Vector2.Zero)
        };
        // 不写入共享资源。需要独立动画参数的材质可在 Inspector 勾选 Local To Scene。
        Target.Material = selected ?? _original;
        ApplyOffset(offset);
    }
}
