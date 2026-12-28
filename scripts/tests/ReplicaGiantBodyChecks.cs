#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Core;
using Kuros.Managers;

public partial class ReplicaCoreProbe
{
    private async Task GiantBodyChecks(Node2D room, Node2D other, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        void Pick(int n)
        {
            string id = $"BuildReplica_B_{n:000}";
            var card = manager.FindEffectById(id);
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card))
                && player.EffectController.GetEffect(id) != null, $"{id} selected for giant footprint checks");
        }
        StaticBody2D Wall(Vector2 at, Vector2 size)
        {
            var wall = new StaticBody2D { Position = room.ToLocal(at) };
            wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = size } });
            room.AddChild(wall);
            return wall;
        }
        PlayerReplica[] Twins() => room.GetChildren().OfType<PlayerReplica>().Where(AttackContext.Live).ToArray();

        // 同一落点距墙 64 px。普通脚底半宽 49.5 px 能放，巨像半宽 79.2 px 必须内移。
        var cursor = new Vector2(400, 0);
        var wall = Wall(new(474, 0), new(20, 1000));
        Aim(player, cursor);
        await Frames(4);
        await Key();
        Check(core.Projection is PlayerReplica normal && normal.GlobalPosition.DistanceTo(cursor) < .1f,
            "ordinary replica fits beside the wall before B007");
        await Key();
        Pick(7);
        await Key();
        Check(core.Projection is PlayerReplica, "B007 finds nearby space for the larger footprint");
        var twin = (PlayerReplica)core.Projection!;
        var point = twin.GlobalPosition;
        float radius = (point / new Vector2(1, core.DeployVerticalRatio)).Length();
        Check(point.X <= 384.8f && point.DistanceTo(cursor) <= 161 && radius is >= 239.9f and <= 480.1f,
            $"B007 stays near cursor, within annulus and clear of the wall, point {point}");

        // 一侧持续挤压。守卫与巨像横向接触距离为 49.5 + 79.2 px。
        wall.GlobalPosition = new(-75, 0);
        var guard = Guard(room, point + Vector2.Right * 270);
        await Frames(4);
        float drift = 0;
        for (int i = 0; i < 55; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            guard.Velocity = Vector2.Left * 360;
            guard.MoveAndSlide();
            drift = Mathf.Max(drift, point.DistanceTo(twin.GlobalPosition));
        }
        float gap = guard.GlobalPosition.X - twin.GlobalPosition.X;
        Check(gap is > 128 and < 131 && drift < .05f, $"B007 blocks guard pressure, gap {gap}, drift {drift}");
        guard.QueueFree();
        await Frames(4);

        // 本体左侧只有 65 px 空间，换位会让巨像卡进墙内。
        Pick(5);
        player.IgnoreHitStateOnDamage = true;
        player.DamageMergeWindow = 0;
        Check(player.TakeDamage(1) && core.State.SwapCooldown == 0 && player.GlobalPosition.IsZeroApprox()
            && twin.GlobalPosition == point, "B005 rejects a destination too narrow for the giant without spending cooldown");
        wall.QueueFree();
        await Frames(4);
        Check(!player.TakeDamage(1) && player.GlobalPosition == point && twin.GlobalPosition.IsZeroApprox(),
            "B005 succeeds after clearing the same giant destination");
        await Key();
        player.GlobalPosition = Vector2.Zero;
        Pick(6);
        Aim(player, cursor);
        await Key();
        var pair = Twins();
        Check(pair.Length == 2 && pair.All(t => Mathf.IsEqualApprox(t.GlobalScale.X, .528f))
            && pair.Any(t => t.GlobalPosition.DistanceTo(cursor) < .1f)
            && pair.Any(t => t.GlobalPosition.DistanceTo(-cursor) < .1f), "B006 places two full giants symmetrically");
        await Key();
        wall = Wall(new(-474, 0), new(20, 1000));
        await Frames(4);
        await Key();
        pair = Twins();
        Check(pair.Length == 2 && pair.Any(t => t.GlobalPosition.DistanceTo(cursor) < .1f)
            && pair.Any(t => t.GlobalPosition.X is >= -384.8f and < 0),
            "B006 blocked mirror uses enlarged footprint in fallback search");
        await Key();
        wall.QueueFree();

        // 封住整个部署环，保留本体周围 200×200 的空地。
        var walls = new[] { Wall(new(400, 0), new(600, 1200)), Wall(new(-400, 0), new(600, 1200)),
            Wall(new(0, 350), new(200, 500)), Wall(new(0, -350), new(200, 500)) };
        await Frames(4);
        core.State.Battery = 1;
        await Key();
        Check(!core.Deployed && Twins().Length == 0 && core.Battery == 1,
            "B007 no legal placement cancels both giants and spends no charge");
        foreach (var obstacle in walls) obstacle.QueueFree();
        manager.ClearBuildState();
    }
}
#endif
