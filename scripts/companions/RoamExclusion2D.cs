using Godot;
using Kuros.Scenes;

namespace Kuros.Companions;

/// <summary>约束同房自主移动的矩形区域。仅参与路径计算，不作为物理阻挡或受击判定。</summary>
[GlobalClass]
public partial class RoamExclusion2D : Node2D
{
    internal const string Group = "companion_roam_exclusions";
    [Export] public RoomScope2D? Scope { get; set; }
    [Export] public bool Enabled { get; set; } = true;
    [Export] public Vector2 Size { get; set; } = new(100, 100);
    [Export] public Godot.Collections.Array<Node2D> DetourPoints { get; set; } = new();
    [Export] public bool UseCorners { get; set; } = true;
    public override void _EnterTree() => AddToGroup(Group);

    public virtual bool IsActive => Enabled && IsInsideTree() && CanProcess() && !IsQueuedForDeletion()
        && Size.IsFinite() && Size.X > 0 && Size.Y > 0 && !Mathf.IsZeroApprox(GlobalTransform.Determinant())
        && (Scope == null || IsInstanceValid(Scope) && Scope.IsInsideTree() && !Scope.IsQueuedForDeletion()
            && Scope.GetWorld2D() == GetWorld2D());

    internal bool InRoom(RoomScope2D? room) => IsActive && (Scope != null
        ? Scope == room : RoomScope2D.TryResolve(this, out var owner) && owner == room);

    public bool Contains(Vector2 point) => IsActive && Inside(ToLocal(point), Size * 0.5f);
    public bool Intersects(Vector2 from, Vector2 to) =>
        IsActive && Crosses(ToLocal(from), ToLocal(to), Size * 0.5f);

    internal static bool Inside(Vector2 point, Vector2 half) =>
        Mathf.Abs(point.X) <= half.X && Mathf.Abs(point.Y) <= half.Y;

    // 在矩形自身的坐标系裁剪整段位移，含擦边、平行和一步穿越。
    internal static bool Crosses(Vector2 from, Vector2 to, Vector2 half)
    {
        float enter = 0, exit = 1;
        for (int i = 0; i < 2; ++i)
        {
            float delta = to[i] - from[i];
            if (Mathf.IsZeroApprox(delta))
            {
                if (Mathf.Abs(from[i]) > half[i]) return false;
                continue;
            }
            float a = (-half[i] - from[i]) / delta, b = (half[i] - from[i]) / delta;
            enter = Mathf.Max(enter, Mathf.Min(a, b));
            exit = Mathf.Min(exit, Mathf.Max(a, b));
            if (enter > exit) return false;
        }
        return true;
    }
}
