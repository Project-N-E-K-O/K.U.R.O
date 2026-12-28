using Godot;
using System.Linq;
using System.Threading.Tasks;
using Kuros.Actors.Heroes;
using Kuros.Builds.BuildCore;
using Kuros.Builds.Replica;
using Kuros.Environments;
using Kuros.Managers;

public partial class ReplicaCoreProbe
{
#if DEBUG
    private async Task EnemyBodyChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        var manager = BuildSelectionManager.Instance;
        void Pick(string suffix)
        {
            var card = manager.FindEffectById("BuildReplica_" + suffix);
            Check(card != null && manager.DebugPick(player, manager.EffectPool.IndexOf(card)), "picked " + suffix);
        }
        Pick("C_006");
        Aim(player, new(340, 0));
        var lead = await Summon(room, player, core, "Normal_guard1", pair: true);
        SampleEnemy Second() => room.GetChildren().OfType<SampleEnemy>()
            .Single(a => a != core.Projection && a.CombatProfile != null);
        var second = Second();
        // 两个拳套安保从相邻两排追同一目标，记录整段而非攻击结束后的分离距离。
        var target = Guard(room, lead.GlobalPosition + new Vector2(520, 0));
        var start = lead.GlobalPosition;
        float minGap = float.PositiveInfinity;
        for (int i = 0; i < 110; i++)
        {
            await Frames();
            minGap = Mathf.Min(minGap, lead.GlobalPosition.DistanceTo(second.GlobalPosition));
        }
        Capture("enemy-body-chase");
        Check(lead.CombatTarget == target && second.CombatTarget == target && lead.GlobalPosition.X > start.X + 200,
            "both C006 fighters pursue the same target");
        // 该型号脚底胶囊的世界直径为 66。即便纵向贴紧，两具中心也不能更近。
        Check(minGap >= 65.9f, $"C006 chase keeps two footprints, minimum gap {minGap:F2}");
        target.QueueFree();
        await Key();
        await Frames(65);
        core.State.Battery = 1;
        Aim(player, new(340, 0));
        lead = await Summon(room, player, core, "Normal_guard1", pair: true);
        second = Second();
        static bool Blocks(CharacterBody2D a, CharacterBody2D b) =>
            a.MoveAndCollide(b.GlobalPosition - a.GlobalPosition, true)?.GetCollider() == b;
        Check(Blocks(lead, second) && Blocks(second, lead), "each projection blocks its sibling");
        Check(Blocks(player, lead) && Blocks(lead, player), "owner and enemy projection block each other");
        var rest = lead.GlobalPosition;
        await Key(90, "move_right");
        Check(lead.GlobalPosition.DistanceTo(rest) < .1f && rest.X - player.GlobalPosition.X is > 98 and < 102,
            $"owner cannot push idle enemy replica, positions {player.GlobalPosition}/{lead.GlobalPosition}");
        Capture("enemy-body-contact");
        // 禁用选敌干扰，只让普通敌人沿脚底向投影移动。
        var guard = Guard(room, rest + Vector2.Right * 220);
        guard.RemoveFromGroup("enemies");
        await Sync();
        Check(Blocks(guard, lead) && Blocks(lead, guard), "hostile and projection block each other");
        for (int i = 0; i < 70; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            guard.Velocity = Vector2.Left * 360;
            guard.MoveAndSlide();
        }
        guard.Velocity = Vector2.Zero;
        Check(lead.GlobalPosition.DistanceTo(rest) < .1f && guard.GlobalPosition.X - rest.X is > 98 and < 102,
            $"hostile cannot push through projection, positions {guard.GlobalPosition}/{lead.GlobalPosition}");
        await Key();
        Check(!IsInstanceValid(lead) && !IsInstanceValid(second) && Blocks(guard, player),
            "recall frees both feet before the dissolve finishes");
        guard.QueueFree();
        await Frames(65);
        player.GlobalPosition = Vector2.Zero;
        Pick("A_006");
        Aim(player, new(340, 0));
        lead = await Summon(room, player, core, "Normal_guard1", pair: true);
        await Key();
        Check(core.LingeringCount == 2 && Blocks(player, lead), "A006 combatants keep blocking until expiry");
        var battery = core.Battery;
        await Key();
        Check(!core.Deployed && core.Battery == battery, "a new player replica cannot spawn inside a lingering enemy body");
        // 从主投影未被副体遮挡的一侧测试，避免斜向扫掠先撞到副体。
        Aim(player, new(340, -135));
        await Key();
        Check(core.Projection is PlayerReplica twin && Blocks(twin, lead) && Blocks(lead, twin),
            "player and enemy replicas block each other in both directions");
        await Frames(90);
        Check(!IsInstanceValid(lead) && !player.TestMove(player.GlobalTransform, Vector2.Right * 450),
            "A006 timeout releases its lane");
        manager.ClearBuildState();
    }
#endif

    private async Task BodyChecks(Node2D room, SamplePlayer player, ReplicaCoreEffect core)
    {
        await Key();
        var twin = (PlayerReplica)core.Projection!;
        var wall = new StaticBody2D { Position = room.ToLocal(twin.GlobalPosition + Vector2.Up * 150) };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(900, 30) } });
        room.AddChild(wall);
        await Frames(3);
        await Key(85, "move_forward");
        float gap = player.GlobalPosition.Y - twin.GlobalPosition.Y;
        Check(twin.GlobalPosition.Y < -320 && gap is > 139 and < 141, $"wall – body gap {gap}, feet {player.GlobalPosition}/{twin.GlobalPosition}");
        Capture("body-wall");
        var stopped = twin.GlobalPosition;
        await Key(36, "move_forward");
        Check(twin.GlobalPosition.DistanceTo(stopped) < .5f && player.GlobalPosition.Y - twin.GlobalPosition.Y > 139,
            "continued wall pressure keeps distinct feet");
        await Key(25, "move_back");
        Check(twin.GlobalPosition.Y > stopped.Y + 40 && player.GlobalPosition.Y - twin.GlobalPosition.Y >= 65,
            "both can reverse away from the wall");
        wall.GlobalPosition = player.GlobalPosition + Vector2.Down * 150;
        await Frames(3);
        await Key(56, "move_back");
        gap = player.GlobalPosition.Y - twin.GlobalPosition.Y;
        Check(gap is > 139 and < 141 && wall.GlobalPosition.Y - player.GlobalPosition.Y < 55,
            $"owner blocked first – body gap {gap}");
        twin.OwnerSpacing = 0;
        await Key(20, "move_back");
        gap = player.GlobalPosition.Y - twin.GlobalPosition.Y;
        Check(gap is >= 65 and < 67, $"disabling spacing keeps real body gap {gap}");
        wall.QueueFree();
        await Key();
        player.GlobalPosition = Vector2.Zero;
        var originalGap = core.MinDeployRange;
        core.MinDeployRange = 12;
        Aim(player, Vector2.Up * 12);
        await Key();
        Check(!core.Deployed, "deployment checks actual owner footprint for small lane gaps");
        core.MinDeployRange = originalGap;
        Aim(player, Vector2.Up * 240);
        var guard = Guard(room, Vector2.Up * 240);
        var below = Guard(room, Vector2.Down * 240);
        await Frames(4);
        float charge = core.Battery;
        await Key();
        Check(!core.Deployed && core.Battery >= charge, "occupied lanes reject deployment without losing charge");
        below.QueueFree();
        await Frames(3);
        Aim(player, Vector2.Down * 240);
        await Key();
        twin = (PlayerReplica)core.Projection!;
        Check(twin.GlobalPosition.Y > 0, "downward cursor selects lower lane");
        stopped = twin.GlobalPosition;
        guard.GlobalPosition = stopped + Vector2.Left * 300;
        await Frames(3);
        float drift = 0f;
        for (int i = 0; i < 165; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            guard.Velocity = Vector2.Right * 360;
            guard.MoveAndSlide();
            drift = Mathf.Max(drift, stopped.DistanceTo(twin.GlobalPosition));
        }
        float separation = stopped.X - guard.GlobalPosition.X;
        Check(drift < .05f && separation is > 98 and < 105,
            $"guard pressure on idle copy: gap={separation:F2}, drift={drift:F3}");
        guard.Velocity = Vector2.Zero;
        var origin = guard.GlobalPosition;
        Input.ActionPress("move_left");
        await Frames(4);
        await Key(3,"dash");
        await Frames(36);
        Input.ActionRelease("move_left");
        await Frames(6);
        Check(twin.GlobalPosition.X - guard.GlobalPosition.X >= 98 && guard.GlobalPosition.DistanceTo(origin) < .5f &&
            player.GlobalPosition.X < stopped.X - 120, "copy cannot dash through a guard or push it, owner moves in free lane");
        await Key();
        await Frames(4);
        Check(!IsInstanceValid(twin) && !guard.TestMove(guard.GlobalTransform, Vector2.Right * 180),
            "recall immediately releases body footprint");
        await Frames(100);
        player.GlobalPosition = Vector2.Zero;
        guard.GlobalPosition = Vector2.Left * 600;
        Aim(player, Vector2.Up * 240);
        await Frames(4);
        await Key();
        twin = (PlayerReplica)core.Projection!;
        stopped = twin.GlobalPosition;
        // 模拟敌人瞬移到分身脚底。即使从重叠中主动走出，也只能移动输入允许的距离。
        guard.GlobalPosition = stopped + Vector2.Left * 45;
        await Frames(5);
        Check(twin.GlobalPosition.DistanceTo(stopped) < .05f, "forced overlap cannot eject stationary copy");
        var ownerStart = player.GlobalPosition;
        await Key(18, "move_right");
        var copyTravel = twin.GlobalPosition - stopped;
        var playerTravel = player.GlobalPosition - ownerStart;
        Check(playerTravel.X > 60 && copyTravel.DistanceTo(playerTravel) < 1,
            $"no external push while leaving overlap: owner={playerTravel}, copy={copyTravel}");
        guard.QueueFree();
        var landing = twin.GlobalPosition;
        var region = new FallRegion { Position = room.ToLocal(landing) };
        var zone = new FallActivationArea();
        zone.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(900, 900) } });
        region.AddChild(zone);
        room.AddChild(region);
        await Sync();
        var fall = player.GetChildren().OfType<PlayerFallController>().Single();
        Check(!fall.IsSafe(region, landing) && fall.IsSafe(region, landing + Vector2.Right * 250),
            "fall return avoids only the occupied body, nearby ground is still valid");
        await Key();
        Check(fall.IsSafe(region, landing), "fall return can use the same point during the visual afterimage");
        region.QueueFree();
    }
}
