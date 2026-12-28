using Godot;
using Kuros.Companions;
using Kuros.Scenes;
using System.Linq;
using System.Threading.Tasks;

public partial class SearchlightProbe : Node2D
{
    private async Task CheckRoam()
    {
        // 隔离灯的伤害与空气墙，只检验真实同伴的任务、目标选择和平滑后的实际位移。
        foreach (var beam in Alarm.Beams) beam.Enabled = false;
        Alarm.Player = null;
        await Frames(2);
        foreach (var area in Companion.ActiveRoamExclusions) area.Enabled = false;
        var tasks = Companion.Tasks!;
        tasks.Cancel();
        Companion.ClampToBoundary = false;
        Companion.EnableFreeRoam = true;
        Companion.WanderInterval = 30;
        Companion.FreeRoamSpeed = 3000;
        Companion.FollowSmoothing = 26;
        Companion.MoveRangeMax = 5000;
        Companion.RoamClearance = 4;
        Companion.StopMoving();

        var fixture = new Node2D { Name = "RotatedFixture", Rotation = .31f, Scale = new Vector2(1.2f, .85f) };
        Room.AddChild(fixture);
        fixture.GlobalPosition = Scope.ToGlobal(Scope.Bounds.GetCenter());
        var zone = new RoamExclusion2D
        {
            Name = "QuietLane", Scope = Scope, Size = new Vector2(180, 350), Position = new Vector2(17, -31)
        };
        fixture.AddChild(zone);
        var start = zone.ToGlobal(new Vector2(-440, 0));
        var end = zone.ToGlobal(new Vector2(440, 0));
        var middle = zone.GlobalPosition;
        Companion.GlobalPosition = start;
        bool External(P2MovementIntent intent, P2TaskKind kind, Vector2 point) =>
            tasks.TryExternalCommand(intent, kind, point, null, out _);
        Check(zone.IsActive && zone.Contains(middle) && !zone.Contains(start) && !zone.Contains(end)
            && zone.Intersects(start, end) && zone.Intersects(zone.ToGlobal(new(-150, -210)), zone.ToGlobal(new(150, 210))),
            "rotated and scaled scope checks the full segment between two safe endpoints");
        Check(!Companion.TryPlanRoam(zone.ToGlobal(new(91, 0)), out _)
            && !External(P2MovementIntent.Autonomous, P2TaskKind.MoveTo, middle) && !tasks.Active,
            "autonomous targets use the actor footprint and reject the protected strip");
        Check(!External(P2MovementIntent.Autonomous, P2TaskKind.HoldPosition, end),
            "autonomous movement cannot claim a dispatch action");

        var separate = new RoomScope2D { Bounds = Scope.Bounds, Position = Scope.Bounds.Size * 2 };
        Scope.AddChild(separate);
        var duplicate = new RoamExclusion2D { Scope = separate, Size = zone.Size * 6, Position = zone.Position };
        fixture.AddChild(duplicate);
        Check(Companion.ActiveRoamExclusions.SequenceEqual(new[] { zone }),
            "identical geometry assigned to another room has no effect here");
        zone.UseCorners = false;
        Check(!Companion.TryPlanRoam(end, out _)
            && !tasks.TryExternalCommand(P2MovementIntent.Autonomous, P2TaskKind.MoveTo, end, null, out var why)
            && !string.IsNullOrWhiteSpace(why) && !tasks.Active,
            "no route rejects the original destination with a reason and does not pick a replacement");
        foreach (int side in new[] { -1, 1 })
        {
            var waypoint = new Marker2D { Position = new Vector2(230 * side, -380) };
            zone.AddChild(waypoint);
            zone.DetourPoints.Add(waypoint);
        }
        Check(Companion.TryPlanRoam(end, out var configured) && configured.Length >= 3 && configured[^1] == end
            && configured.Take(configured.Length - 1).All(p => zone.DetourPoints.Any(m => m.GlobalPosition == p)),
            "configured detours preserve the original world destination");
        zone.DetourPoints.Clear();
        zone.UseCorners = true;
        Check(Companion.TryPlanRoam(end, out var automatic) && automatic.Length >= 3 && automatic[^1] == end,
            "automatic corner routing avoids a rotated region");
        Check(External(P2MovementIntent.Autonomous, P2TaskKind.MoveTo, end)
            && tasks.Source == P2TaskSource.External && tasks.Intent == P2MovementIntent.Autonomous && !tasks.HasPlayerOrder,
            "external roaming is accepted without dispatch authority");
        bool crossed = false;
        var previous = start;
        for (int i = 0; i < 160 && tasks.Active; ++i)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            crossed |= zone.Intersects(previous, Companion.GlobalPosition);
            previous = Companion.GlobalPosition;
        }
        Check(!crossed && !tasks.Active && tasks.Stage == P2TaskStage.Completed
            && Companion.GlobalPosition.DistanceTo(end) <= Companion.ArriveDistance,
            "actual external movement avoids the entire strip and reaches its requested destination");

        foreach (bool external in new[] { false, true })
        {
            Companion.GlobalPosition = start;
            bool accepted = external ? External(P2MovementIntent.Dispatch, P2TaskKind.HoldPosition, middle)
                : tasks.TryCommand(P2TaskKind.HoldPosition, middle);
            Check(accepted && tasks.HasPlayerOrder && tasks.Intent == P2MovementIntent.Dispatch
                && tasks.Source == (external ? P2TaskSource.External : P2TaskSource.Player),
                $"explicit {(external ? "external" : "local")} dispatch retains its source");
            await Until(() => tasks.Stage == P2TaskStage.Holding);
            long id = tasks.TaskId;
            Check(zone.Contains(Companion.GlobalPosition) && !External(P2MovementIntent.Autonomous, P2TaskKind.MoveTo, end)
                && tasks.Active && tasks.TaskId == id, "idle requests cannot displace a guard inside the strip");
            tasks.Cancel();
            await Until(() => !zone.Contains(Companion.GlobalPosition));
            Check(!tasks.Active && !tasks.HasPlayerOrder && Companion.RoamPath.Count <= 1,
                "a cancelled guard can leave the region without a new order");
        }

        Companion.GlobalPosition = start;
        zone.Enabled = false;
        Check(Companion.TryPlanRoam(end, out var direct) && direct.Length == 1
            && External(P2MovementIntent.Autonomous, P2TaskKind.MoveTo, end),
            "disabled regions restore a straight route");
        zone.Enabled = true;
        zone.UseCorners = false;
        await Until(() => !tasks.Active);
        Check(tasks.Stage == P2TaskStage.Failed && Companion.GlobalPosition.IsEqualApprox(start),
            "a newly blocked route fails before the first unsafe step");

        // 在同一帧重放一个已知方向。区域放在真实锚点与候选点之间，避免依赖测试房摆放。
        Player.GlobalPosition = fixture.GlobalPosition;
        var anchor = Player.GetNodeOrNull<Node2D>(Companion.CompanionAnchorPath)?.GlobalPosition ?? Player.GlobalPosition;
        const ulong seed = 971;
        GD.Seed(seed);
        float angle = GD.Randf() * Mathf.Tau;
        var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        Companion.MoveRangeMin = Companion.MoveRangeMax = 800;
        Companion.RoamAttempts = 1;
        Companion.WanderInterval = .01f;
        Companion.TargetSmoothing = 3;
        var candidate = anchor + direction * Companion.MoveRangeMax;
        Companion.GlobalPosition = anchor;
        zone.GlobalPosition = candidate;
        Companion.StopMoving();
        GD.Seed(seed);
        Companion._PhysicsProcess(.05);
        Check(Companion.RoamPath.Count == 0 && Companion.GlobalPosition.IsEqualApprox(anchor),
            "local roam waits at a safe point when its only candidate is blocked");
        zone.GlobalPosition = anchor.Lerp(candidate, .5f);
        zone.UseCorners = true;
        Companion.StopMoving();
        GD.Seed(seed);
        Companion._PhysicsProcess(.05);
        Check(Companion.RoamPath.Count >= 2 && Companion.RoamPath[^1].IsEqualApprox(candidate),
            "local random movement checks the entire route on its first frame");
        crossed = zone.Intersects(anchor, Companion.GlobalPosition);
        Companion.WanderInterval = 30;
        for (int i = 0; i < 150 && Companion.RoamPath.Count > 0; ++i)
        {
            previous = Companion.GlobalPosition;
            Companion._PhysicsProcess(i % 4 == 0 ? .15 : .016);
            crossed |= zone.Intersects(previous, Companion.GlobalPosition);
        }
        Check(!crossed && Companion.GlobalPosition.DistanceTo(candidate) <= Companion.ArriveDistance,
            "smoothed local turns and large physics steps cannot cut through the lane");
        zone.GlobalPosition = middle;
        Player.GlobalPosition = end;
        Companion.GlobalPosition = start;
        Companion.StopMoving();
        Companion.MoveRangeMin = 100;
        Companion.MoveRangeMax = 300;
        Companion.FollowRangeMin = 60;
        Companion.FollowRangeMax = 120;
        Companion.FollowMaxDuration = .5f;
        Companion.FollowSpeed = 2400;
        zone.UseCorners = false;
        for (int i = 0; i < 20; i++) Companion._PhysicsProcess(.1);
        Check(Companion.IsFollowingMode && Companion.WaitingForSafeRoute && Companion.GlobalPosition.IsEqualApprox(start),
            "automatic catch-up waits through repeated timeouts when no route is available");
        zone.UseCorners = true;
        crossed = false;
        for (int i = 0; i < 60 && Companion.GlobalPosition.DistanceTo(end) > 300; i++)
        {
            previous = Companion.GlobalPosition;
            Companion._PhysicsProcess(.04);
            crossed |= zone.Intersects(previous, Companion.GlobalPosition);
        }
        Check(!crossed && !Companion.WaitingForSafeRoute && Companion.GlobalPosition.DistanceTo(end) <= 300,
            $"fast follow resumes via safe corners (crossed={crossed}, waiting={Companion.WaitingForSafeRoute}, distance={Companion.GlobalPosition.DistanceTo(end)})");

        Companion.StopMoving();
        Companion.GlobalPosition = start;
        Player.GlobalPosition = middle;
        Check(tasks.TryCommand(P2TaskKind.Recall), "recall starts even when player is in a hazard");
        crossed = false;
        for (int i = 0; i < 50; i++)
        {
            previous = Companion.GlobalPosition;
            Companion._PhysicsProcess(.05);
            crossed |= zone.Intersects(previous, Companion.GlobalPosition);
        }
        Check(!crossed && Companion.WaitingForSafeRoute && tasks.Active, "recall waits outside a hazardous goal");
        zone.Enabled = false;
        for (int i = 0; i < 50 && tasks.Active; i++) Companion._PhysicsProcess(.05);
        Check(!Companion.WaitingForSafeRoute && !tasks.Active && tasks.Stage == P2TaskStage.Completed,
            "deactivating the last hazard resumes the same recall");
        fixture.QueueFree();
        separate.QueueFree();
        await Frames(2);
        Check(Companion.ActiveRoamExclusions.Count == 0, "unloading a fixture clears its optional roam constraints");
    }
}
