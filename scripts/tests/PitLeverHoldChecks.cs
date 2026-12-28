using Godot;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Scenes;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task CheckMovingHold(Node2D room, SamplePlayer player, P2CompanionController companion)
    {
        var nodes = room.FindChildren("*", "", true, false);
        var levers = nodes.OfType<MultiLeverChestAccess>().Single().Levers;
        var tasks = companion.Tasks!;
        Check(levers.Count == 2 && levers.All(l => l.CompanionHandle is { FollowWhileHolding: true }),
            "both moving handles explicitly allow following");
        var handle = levers[0].CompanionHandle!;
        var other = levers[1].CompanionHandle!;
        var platform = nodes.OfType<FallMovingPlatform>().Single(p => p.IsAncestorOf(handle));
        Check(platform.Speed > 0 && platform.TravelOffset.Length() > handle.Reach, "moving platform has real travel");

        async Task Ticks(int count = 1)
        {
            for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        }

        async Task Press(CompanionInteractable2D target)
        {
            Check(tasks.TryCommand(target.Kind, target: target), "Yui accepts the specified moving handle");
            var limit = Mathf.CeilToInt(tasks.TravelTimeout * Engine.PhysicsTicksPerSecond) + 2;
            for (int i = 0; tasks.Active && target.Holder == null && i < limit; i++) await Ticks();
            Check(target.Holder == companion && tasks.IsHoldingMechanism, "Yui reaches the live action point");
        }

        await Press(handle);
        var id = tasks.TaskId;
        var origin = handle.Point;
        var start = companion.GlobalPosition;
        var paused = GetTree().Paused;
        try
        {
            GetTree().Paused = true;
            await Frames(4);
            Check(companion.GlobalPosition.IsEqualApprox(start) && handle.Point.IsEqualApprox(origin)
                && handle.Holder == companion, "pause preserves position and hold");
        }
        finally { GetTree().Paused = paused; }

        // 从任意入场相位覆盖一次真实折返，检查持续持有而非不断松手重按。
        var cycle = levers[0].Cycle;
        var span = Mathf.CeilToInt(platform.TravelOffset.Length() / platform.Speed * Engine.PhysicsTicksPerSecond);
        var last = origin;
        var firstStep = Vector2.Zero;
        bool turned = false, tracked = true;
        for (int i = 0; i < span + 12; i++)
        {
            await Ticks();
            var step = handle.Point - last;
            last = handle.Point;
            if (firstStep.IsZeroApprox()) firstStep = step;
            turned |= firstStep.Dot(step) < 0;
            tracked &= companion.GlobalPosition.DistanceTo(last) <= handle.Reach && handle.Holder == companion
                && levers[0].Fraction == 1 && levers[0].Cycle == cycle && tasks.TaskId == id;
        }
        Check(turned && tracked && other.Holder == null, "same hold survives motion and reversal without renewing the window");

        // 在同一位置重叠的异房实例不能顶替当前目标。
        var foreign = new Node2D { Name = "Copy" };
        GetTree().Root.AddChild(foreign);
        foreign.GlobalPosition = handle.Point;
        foreign.AddChild(new RoomScope2D { Bounds = new Rect2(-Vector2.One * handle.Reach, Vector2.One * handle.Reach * 2) });
        var copy = new CompanionInteractable2D { Name = handle.Name, Mode = handle.Mode, FollowWhileHolding = true };
        foreign.AddChild(copy);
        Check(!tasks.TryCommand(copy.Kind, target: copy) && tasks.TaskId == id && handle.Holder == companion,
            "overlapping handle owned by a different room cannot replace the order");
        copy.Reparent(platform);
        var foreignPoint = new Marker2D();
        foreign.AddChild(foreignPoint);
        copy.ActionPoint = foreignPoint;
        Check(!tasks.TryCommand(copy.Kind, target: copy) && tasks.TaskId == id && handle.Holder == companion,
            "a local handle cannot use a coincident action point from another room");
        copy.ActionPoint = null;
        foreign.QueueFree();

        Check(tasks.TryCommand(P2TaskKind.Recall) && handle.Holder == null, "recall releases the original handle");
        await Frames(4);
        Check(levers[0].Fraction < 1, "released moving lever begins to return");
        await Press(copy);
        platform.RemoveChild(copy);
        Check(copy.Holder == null && !tasks.Active && handle.Holder == null,
            "unloading the ordered handle releases without selecting its neighbor");
        copy.Free();
        await Press(other);
        companion.TakeDamage(1);
        Check(other.Holder == null && !tasks.Active, "ordinary hit releases moving hold");
        for (int i = 0; !companion.IsCompanionAvailable && i < Engine.PhysicsTicksPerSecond * 3; i++) await Ticks();
        await Press(other);
        companion.Stun(0.1f);
        Check(other.Holder == null && !tasks.Active, "stun releases moving hold");
        await Ticks(Mathf.CeilToInt(0.1f * Engine.PhysicsTicksPerSecond) + 3);
        await Press(other);
        var towardPlayer = player.GlobalPosition - other.Point;
        companion.GlobalPosition = other.Point + (towardPlayer.IsZeroApprox() ? Vector2.Right : towardPlayer.Normalized()) * (3 * other.Reach);
        await Ticks(3);
        Check(other.Holder == null && !tasks.IsHoldingMechanism, "displacement beyond reach releases instead of snapping back");

        // 未授权持续跟随的普通机关沿用原有的原地操作。
        handle.FollowWhileHolding = false;
        try
        {
            companion.GlobalPosition = handle.Point;
            await Press(handle);
            await Ticks(Mathf.CeilToInt(handle.Reach * 3 / platform.Speed * Engine.PhysicsTicksPerSecond) + 4);
            Check(handle.Holder == null && !tasks.IsHoldingMechanism, "a static hold never follows a departing handle");
        }
        finally
        {
            tasks.Cancel();
            handle.FollowWhileHolding = true;
        }
    }
}
