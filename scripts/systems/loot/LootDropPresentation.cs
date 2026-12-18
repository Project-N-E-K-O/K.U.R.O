using Godot;
using Kuros.Core;

namespace Kuros.Systems.Loot;

/// <summary>掉落出生点、抛物线与落点的可复用配置；运行时随机结果保存在每个实例的计划中。</summary>
[Tool, GlobalClass]
public partial class LootDropPresentation : Resource
{
    /// <summary>相对于掉落来源的 Marker2D 路径；留空使用来源根节点，未找到时也回退到根节点。</summary>
    [Export] public NodePath SpawnPointPath { get; set; } = new();
    /// <summary>关闭后直接在出生点生成，仍允许播放出生特效。</summary>
    [Export] public bool Animate { get; set; } = true;
    [ExportGroup("Flight")]
    [Export] public Vector2 HeightRange { get; set; } = new(100, 160);
    [Export] public Vector2 DurationRange { get; set; } = new(0.45f, 0.7f);
    /// <summary>最高点占飞行总时长的比例；小于 0.5 时上升更快、下降更慢。</summary>
    [Export] public Vector2 ApexRatioRange { get; set; } = new(0.4f, 0.5f);
    [Export] public Vector2 StartDelayRange { get; set; } = new(0, 0.06f);
    [ExportGroup("Landing")]
    [Export] public Vector2 LandingXRange { get; set; } = new(-60, 60);
    [Export] public Vector2 LandingYRange { get; set; } = new(-15, 15);
    /// <summary>检测出生点至落点之间的环境，避免穿墙或将中心落在障碍内；0 关闭检测。</summary>
    [Export(PropertyHint.Layers2DPhysics)] public uint LandingCollisionMask { get; set; } = 1;
    [Export(PropertyHint.Range, "0,100,1")] public float LandingClearance { get; set; } = 8;
    [ExportGroup("Visuals")]
    /// <summary>相对于掉落物的视觉容器；不存在时自动寻找绘图节点，不移动碰撞与阴影。</summary>
    [Export] public NodePath VisualRootPath { get; set; } = new("Visual");
    [Export] public NodePath ShadowPath { get; set; } = new("Shadow");
    [Export(PropertyHint.Range, "0.1,1,0.05")] public float ShadowMinScale { get; set; } = 0.5f;
    /// <summary>同一条目成功生成一批物品时在出生点播放一次；空结果/全部失败不播放。</summary>
    [Export] public Godot.Collections.Array<LootSpawnEffect> SpawnEffects { get; set; } = new();

    public Vector2 ResolveOrigin(GameActor source) =>
        (!SpawnPointPath.IsEmpty ? source.GetNodeOrNull<Node2D>(SpawnPointPath) : null)?.GlobalPosition ?? source.GlobalPosition;

    internal LootDropMotionPlan RollPlan(GameActor source, Vector2 origin, RandomNumberGenerator rng)
    {
        Vector2 target = origin;
        for (int i = 0; i < 8; i++)
        {
            var candidate = origin + new Vector2(Roll(rng, LandingXRange), Roll(rng, LandingYRange));
            if (IsClear(source, origin, candidate)) { target = candidate; break; }
        }
        return PlanTo(origin, target, rng);
    }

    internal LootDropMotionPlan PlanTo(Vector2 origin, Vector2 target, RandomNumberGenerator rng)
    {
        return new(origin, target, Mathf.Max(0, Roll(rng, HeightRange)),
            Mathf.Max(0.05f, Roll(rng, DurationRange)), Mathf.Clamp(Roll(rng, ApexRatioRange), 0.1f, 0.9f),
            Mathf.Max(0, Roll(rng, StartDelayRange)), Mathf.Clamp(ShadowMinScale, 0.1f, 1));
    }

    internal bool IsClear(Node2D source, Vector2 origin, Vector2 target)
    {
        if (LandingCollisionMask == 0) return true;
        var space = source.GetWorld2D().DirectSpaceState;
        var exclude = new Godot.Collections.Array<Rid>();
        if (source is CollisionObject2D body) exclude.Add(body.GetRid());
        if (!origin.IsEqualApprox(target))
        {
            using var ray = PhysicsRayQueryParameters2D.Create(origin, target, LandingCollisionMask);
            ray.Exclude = exclude; ray.CollideWithAreas = false; ray.HitFromInside = true;
            if (space.IntersectRay(ray).Count > 0) return false;
        }
        using var shape = new CircleShape2D { Radius = Mathf.Max(0.1f, LandingClearance) };
        using var query = new PhysicsShapeQueryParameters2D
        {
            Shape = shape, Transform = new Transform2D(0, target), CollisionMask = LandingCollisionMask,
            Exclude = exclude, CollideWithAreas = false, CollideWithBodies = true
        };
        return space.IntersectShape(query, 1).Count == 0;
    }

    private static float Roll(RandomNumberGenerator rng, Vector2 range) =>
        rng.RandfRange(Mathf.Min(range.X, range.Y), Mathf.Max(range.X, range.Y));
}

/// <summary>单枚掉落一次抽样的完整轨迹。地面位置与视觉离地高度独立，排序不使用腾空后的坐标。</summary>
public readonly record struct LootDropMotionPlan(Vector2 Origin, Vector2 Target, float Height, float Duration,
    float ApexRatio, float StartDelay, float ShadowMinScale)
{
    /// <summary>相对地面起点的世界空间视觉偏移，落地时归零。普通掉落默认为零。</summary>
    public Vector2 InitialVisualOffset { get; init; }

    public float HeightAt(float progress)
    {
        float t = Mathf.Clamp(progress, 0, 1);
        float q = t <= ApexRatio ? 1 - t / ApexRatio : (t - ApexRatio) / (1 - ApexRatio);
        return Height * (1 - q * q);
    }
}
