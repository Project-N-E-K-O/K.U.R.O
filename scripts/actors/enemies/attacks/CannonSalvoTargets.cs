using Godot;
using System;
using System.Linq;

namespace Kuros.Actors.Enemies.Attacks;

/// <summary>直属 Marker2D 按从罐侧到入口的顺序摆放。以首尾连线判断玩家进度，整轮只在起手时选方向。</summary>
[GlobalClass]
public partial class CannonSalvoTargets : Node2D
{
    [Export(PropertyHint.Range, "0,1,0.01")] public float ReverseAt { get; set; } = .5f;
    [Export] public Marker2D? SalvoPost { get; set; }
    [Export] public Marker2D? InterceptPost { get; set; }
    [Export] public Marker2D? BeltEdge { get; set; }
    [Export] public Marker2D? AssistJar { get; set; }
    [Export] public Marker2D? FloodImpact { get; set; }
    [Export] public Marker2D? FloodLimit { get; set; }
    [Export(PropertyHint.Range, "0,3000,10")] public float FloodHalfHeight { get; set; } = 1190;
    [Export(PropertyHint.Range, "0,1000,10")] public float RouteHysteresis { get; set; } = 180;
    [Export(PropertyHint.Range, "0,10,0.1")] public float InterceptCooldown { get; set; } = 4;
    [Export(PropertyHint.Range, "0,500,10")] public float InterceptTolerance { get; set; } = 90;

    // 从炮位向入口为正。朝罐越线立即切招，退回带上要多走一段才重新允许齐射。
    internal bool TowardRight => SalvoPost != null && BeltEdge != null
        && BeltEdge.GlobalPosition.X > SalvoPost.GlobalPosition.X;

    internal bool OnRoute(Vector2 player, bool returningToBelt)
        => BeltEdge != null && (player.X - BeltEdge.GlobalPosition.X) * (TowardRight ? 1 : -1)
            >= (returningToBelt ? RouteHysteresis : 0);

    public Marker2D[] Snapshot(Vector2 playerPosition)
    {
        var points = GetChildren().OfType<Marker2D>().Where(p => !p.IsQueuedForDeletion()).ToArray();
        if (points.Length < 2) return [];
        var axis = points[^1].GlobalPosition - points[0].GlobalPosition;
        if (axis.IsZeroApprox()) return [];
        float progress = (playerPosition - points[0].GlobalPosition).Dot(axis) / axis.LengthSquared();
        if (BeltEdge != null ? !OnRoute(playerPosition, false) : progress < 0) return [];
        if (progress >= ReverseAt) Array.Reverse(points);
        return points;
    }
}
