using Godot;

namespace Kuros.Environments;

/// <summary>只在同一容器、同款墙的相邻端点显示遮缝图。后绘制的墙负责接缝两侧的覆盖。</summary>
[GlobalClass]
public partial class WallSeamCover : Node2D
{
    [ExportGroup("墙段接缝检测")]
    [Export] public Marker2D? LeftCheck { get; set; }
    [Export] public Marker2D? RightCheck { get; set; }
    [Export(PropertyHint.Range, "0,10,0.1")] public float SnapTolerance { get; set; } = 1f;
    [Export] public Sprite2D? WallFace { get; set; }

    [ExportGroup("装饰挂点")]
    [Export] public Marker2D? LeftSeam { get; set; }
    [Export] public Marker2D? RightSeam { get; set; }

    private bool _refreshQueued;
    private Rect2 _fullFace;
    private Vector2 _fullOffset;

    public override void _Ready()
    {
        if (WallFace == null || WallFace.RegionEnabled) return;
        _fullFace = WallFace.GetRect();
        _fullOffset = WallFace.Offset;
    }

    public override void _EnterTree()
    {
        GetParent().ChildOrderChanged += QueueRefresh;
        QueueRefresh();
    }

    public override void _ExitTree()
    {
        GetParent().ChildOrderChanged -= QueueRefresh;
    }

    private void QueueRefresh()
    {
        // 同帧批量生成或移除墙段时，等摆放结束后只检查一次。
        if (_refreshQueued) return;
        _refreshQueued = true;
        CallDeferred(MethodName.RefreshSeams);
    }

    private void RefreshSeams()
    {
        _refreshQueued = false;
        if (!IsInsideTree()) return;
        LeftSeam?.Hide();
        RightSeam?.Hide();

        Marker2D? joinedLeft = null, joinedRight = null;
        int index = GetIndex();
        foreach (var sibling in GetParent().GetChildren())
        {
            if (sibling is not WallSeamCover other || other == this || other.SceneFilePath != SceneFilePath)
                continue;

            var delta = ToLocal(other.GlobalPosition);
            if (Mathf.Abs(delta.Y) > SnapTolerance || Mathf.Abs(delta.X) <= SnapTolerance)
                continue;

            bool onLeft = delta.X < 0;
            var here = onLeft ? LeftCheck : RightCheck;
            var there = other.ToLocal(GlobalPosition).X < 0 ? other.LeftCheck : other.RightCheck;
            if (here == null || there == null) continue;
            if (ToLocal(here.GlobalPosition).DistanceTo(ToLocal(there.GlobalPosition)) > SnapTolerance)
                continue;

            if (onLeft) joinedLeft = here;
            else joinedRight = here;
            if (other.GetIndex() < index)
                (onLeft ? LeftSeam : RightSeam)?.Show();
        }
        TrimFace(joinedLeft, joinedRight);
    }

    // 墙面在检测点对接，移动、旋转或缩小装饰也不会在柱子背后留下空洞。
    private void TrimFace(Marker2D? left, Marker2D? right)
    {
        if (WallFace == null || !_fullFace.HasArea()) return;
        // 从同一纹理原点计算两端，避免奇数宽贴图左右分别取整产生一像素误差。
        float start = left == null ? 0 : Mathf.Round(WallFace.ToLocal(left.GlobalPosition).X - _fullFace.Position.X);
        float end = right == null ? _fullFace.Size.X : Mathf.Round(WallFace.ToLocal(right.GlobalPosition).X - _fullFace.Position.X);
        float width = end - start;
        WallFace.RegionEnabled = (left != null || right != null) && start >= 0 && end <= _fullFace.Size.X && width > 0;
        if (!WallFace.RegionEnabled)
        {
            WallFace.Offset = _fullOffset;
            return;
        }
        WallFace.RegionRect = new Rect2(start, 0, width, _fullFace.Size.Y);
        float shift = WallFace.Centered ? start + (width - _fullFace.Size.X) / 2 : start;
        WallFace.Offset = _fullOffset + Vector2.Right * shift;
    }
}
