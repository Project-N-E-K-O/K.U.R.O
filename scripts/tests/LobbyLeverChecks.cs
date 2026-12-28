using Godot;
using Kuros.Environments;
using Kuros.Scenes;
using Kuros.Systems;
using Kuros.Systems.Stage;
using System.Linq;
using System.Threading.Tasks;
using RoomKind = Kuros.Tests.ChallengeRoomPreview.Kind;

public partial class PitChallengeProbe
{
    private const string LobbyLeverPath = "res://scenes/newlevels/B_challenge_04.tscn";

    private static TransBelt[] LobbyBelts(GridRoomContent room) =>
        room.FindChildren("*", "", true, false).OfType<TransBelt>().ToArray();

    // 按 1～4 号杆的编号记录初始方向。边界从实际输送区读取，不以带面贴图原点推算。
    private static readonly Vector2[] LobbyInitialDirections = [Vector2.Up, Vector2.Right, Vector2.Left, Vector2.Down];

    private static Rect2 BeltBounds(TransBelt belt)
    {
        var shape = belt.BeltArea!.GetChildren().OfType<CollisionShape2D>().Single();
        return shape.GlobalTransform * shape.Shape.GetRect();
    }

    private static TransBelt[] LobbyLane(TransBelt[] belts, ReboundLever lever) =>
        belts.Where(b => b.ControlSource == lever).ToArray();

    // 先按横向两排或纵向单列分组，再沿各排的输送轴排序，不能把相邻两排当作首尾相接。
    private static TransBelt[][] LobbyRows(TransBelt[] lane, Vector2 direction) =>
        lane.GroupBy(b => BeltBounds(b).GetCenter().Dot(direction.Orthogonal().Abs()))
            .OrderBy(row => row.Key)
            .Select(row => row.OrderBy(b => BeltBounds(b).GetCenter().Dot(direction.Abs())).ToArray()).ToArray();

    private static Rect2 LaneBounds(TransBelt[] lane) =>
        lane.Select(BeltBounds).Aggregate((a, b) => a.Merge(b));

    private async Task CheckLobbyLevers()
    {
        var chest = Trial.Chest;
        var access = (MultiLeverChestAccess)chest.AccessPolicy!;
        var belts = LobbyBelts(Trial.Room);
        var entrance = Player.GlobalPosition;
        Check(Trial.Room.SceneFilePath == LobbyLeverPath && Trial.Room.Footprint == new Vector2I(1, 2)
            && access.Scope == Trial.Scope && access.Levers.Count == 4 && access.OpenCount == 0
            && !_preview.Selector.Visible && !_preview.Cracking.Visible
            && !Trial.Room.FindChildren("*", "", true, false).OfType<LeverLink2D>().Any()
            && access.Levers.Distinct().Count() == 4 && access.Levers.All(l => Trial.Room.IsAncestorOf(l)),
            "official lobby uses four linked levers, one template scope and one fixed layout");
        var levers = access.Levers.ToArray();
        Check(!chest.AllowCompanionOpen && levers.All(l => l.ReturnSeconds == 7.5f)
            && levers[1].CanInteract(Player) && belts.Length == 18
            && belts.All(b => b.Enabled && b.CarryPlayers && b.ControlMode == TransBelt.BeltControlMode.ReverseWhileActive
                && b.Scale.IsEqualApprox(Vector2.One) && b.Surface is { } sprite && sprite.GlobalScale.IsEqualApprox(Vector2.One)
                && b.Speed == 700
                && Mathf.IsEqualApprox(b.Motion.Length() * Engine.PhysicsTicksPerSecond, 700)),
            "four 7.5s corner levers control 18 original-scale belts at 700 px/s, starting at lever 2");
        for (int i = 0; i < levers.Length; i++)
        {
            var lane = LobbyLane(belts, levers[i]);
            var initial = LobbyInitialDirections[i];
            bool vertical = initial.X == 0;
            string scene = vertical ? "res://scenes/environments/trans_belt.tscn" : "res://scenes/environments/trans_belt_fwd.tscn";
            var rows = LobbyRows(lane, initial);
            Check(rows.Length == (vertical ? 1 : 2) && rows.All(row => row.Length == (vertical ? 5 : 2))
                && lane.All(b => b.SceneFilePath == scene && b.Motion.Normalized().IsEqualApprox(initial)),
                $"lever {i + 1} controls every segment on its lane");
            var axis = initial.Abs();
            Check(rows.All(row => row.Zip(row.Skip(1)).All(pair => Mathf.IsEqualApprox(
                BeltBounds(pair.First).End.Dot(axis), BeltBounds(pair.Second).Position.Dot(axis)))),
                $"lever {i + 1} has contiguous carry areas without overlaps or gaps in each row");
            if (!vertical)
            {
                Check(lane.All(b => BeltBounds(b).Size.IsEqualApprox(new Vector2(840, 200)))
                    && rows[0].Zip(rows[1]).All(pair => BeltBounds(pair.First).Position + Vector2.Down * 200
                        == BeltBounds(pair.Second).Position), $"lever {i + 1} has two flush rows of 840 x 200 carry areas");
            }
        }
        await Views("lobby-levers");

        if (!Rendered)
        {
            // 同一组输入，停带时到箱边已错过最早回弹的 2 号杆。恢复后原房重试。
            foreach (var belt in belts) belt.Enabled = false;
            await RunLobbyCircuit(powered: false);
            await Tap(chest.ActionName);
            Check(access.Cycle == 1 && !levers[1].WindowOpen && levers[0].WindowOpen && !access.WindowOpen
                && chest.IsInteractionAvailable(Player) && !chest.IsOpening && !chest.IsUnlocked,
                "without conveyor assistance the first return revokes access before the player opens the chest");
            await Until(() => access.OpenCount == 0, 480);
            await Run("move_right", () => Player.GlobalPosition.X >= levers[1].GlobalPosition.X - 5);
            var top = LaneBounds(LobbyLane(belts, levers[1])).GetCenter();
            await Run("move_forward", () => Player.GlobalPosition.Y <= top.Y + 5);
            foreach (var belt in belts) belt.Enabled = true;
            await Frames(5);
            Check(levers[1].CanInteract(Player) && !chest.IsUnlocked, "the route allows a retry without restarting");
        }
        await RunLobbyCircuit(powered: true);
        Check(access.Cycle == (Rendered ? 1 : 2) && !Trial.Companion.Tasks!.Active && levers[1].Remaining > 0,
            $"solo runner completes 2-1-3-4 without dashing with {levers[1].Remaining:0.00}s left");
        Save("lobby-levers-ready");
        await Open(levers);
        if (!Rendered)
        {
            // 打开宝箱会同时关闭四排传送带，验证仍能沿右带回到入口并进出外圈。
            await Run("move_right", () => Player.GlobalPosition.X >= levers[1].GlobalPosition.X);
            await Run("move_forward", () => Player.GlobalPosition.Y <= entrance.Y);
            var outside = LaneBounds(LobbyLane(belts, levers[3])).End.X + 500;
            await Run("move_right", () => Player.GlobalPosition.X >= outside);
            await Run("move_left", () => Player.GlobalPosition.X <= entrance.X);
            Check(chest.IsOpened && access.OpenCount == 0, "the northeast passage remains open in both directions after payout");
        }

        await Reset();
        access = (MultiLeverChestAccess)Trial.Chest.AccessPolicy!;
        var two = access.Levers[1];
        var handle = two.CompanionHandle!;
        Check(Trial.Companion.Tasks!.TryCommand(handle.Kind, target: handle), "Yui accepts lever 2");
        await Until(() => handle.Holder == Trial.Companion);
        Check(two.Held && two.WindowOpen && access.OpenCount == 1, "Yui activates the lever on contact");
        // 传送带优先于同伴指令执行，接手后下一物理帧才读取到新方向。
        await Frames(Rendered ? 1 : 480);
        Check(two.Held && two.WindowOpen && access.OpenCount == 1 && access.UrgentLever == null
            && LobbyLane(LobbyBelts(Trial.Room), two).All(b => b.Motion.X < 0),
            "Yui holds both rows of the upper lane in reverse without cracking");
        await RunLobbyCircuit(powered: true, assisted: true);
        Check(two.Held && access.UrgentLever == access.Levers[0], "lever 1 limits the window while Yui holds lever 2");
        await Open(access.Levers.ToArray());
        await Frames(4);
        Check(handle.Holder == null && !Trial.Companion.Tasks.IsHoldingMechanism, "opening releases Yui");
        Save("lobby-levers-open");

        if (Rendered) return;
        await Reset();
        var pending = ((MultiLeverChestAccess)Trial.Chest.AccessPolicy!).Levers[1].CompanionHandle!;
        var oldBelts = LobbyBelts(Trial.Room);
        Check(Trial.Companion.Tasks!.TryCommand(pending.Kind, target: pending), "start holding before leaving B04");
        await Until(() => pending.Holder == Trial.Companion);
        await SwitchTo(RoomKind.SingleLever);
        Check(!IsInstanceValid(pending) && oldBelts.All(b => !IsInstanceValid(b))
            && !Trial.Companion.Tasks!.IsHoldingMechanism, "switching rooms drops the hold and all 18 belts");
        await SwitchTo(RoomKind.LobbyLevers);
        Check(Trial.Chest.AccessPolicy is MultiLeverChestAccess { OpenCount: 0, Cycle: 0 },
            "returning to B04 starts with no pending timers");
    }

    // 只使用移动和交互输入。转角对准杆的横坐标和横带的中线，进入右侧缺口时预留输送位移。
    private async Task RunLobbyCircuit(bool powered, bool assisted = false)
    {
        var chest = Trial.Chest;
        var access = (MultiLeverChestAccess)chest.AccessPolicy!;
        var rods = access.Levers;
        var bottom = LaneBounds(LobbyLane(LobbyBelts(Trial.Room), rods[2])).GetCenter();
        async Task Turn(int number)
        {
            await Frames(3);
            var lever = rods[number - 1];
            Check(lever.CanInteract(Player), $"grounded at corner {number}");
            await Tap(lever.ActionName);
            Check(lever.WindowOpen && (number == 4 || !access.WindowOpen), $"lever {number} is active");
        }

        if (!assisted) await Turn(2);
        Check(access.OpenCount == 1 && !chest.TryUnlockAndOpen(Player), "one lever cannot grant access");
        await Run("move_left", () => Player.GlobalPosition.X <= rods[0].GlobalPosition.X + 5, 180);
        await Turn(1);
        if (assisted) Save("lobby-levers-coop");
        await Run("move_back", () => Player.GlobalPosition.Y >= bottom.Y - 5, 180);
        await Turn(3);
        if (!assisted && powered) Save("lobby-levers-south");
        await Run("move_right", () => Player.GlobalPosition.X >= rods[3].GlobalPosition.X - 5, 180);
        await Turn(4);
        Check(access.OpenCount == 4 && access.WindowOpen && !chest.IsUnlocked, "four active levers require manual opening");
        await Run("move_forward", () => Player.GlobalPosition.Y <= chest.GlobalPosition.Y + (powered ? 310 : 100));
        await Run("move_left", () => Player.GlobalPosition.X <= chest.GlobalPosition.X + 255);
        await Frames(2);
        if (powered) Check(chest.CanInteract(Player) && access.WindowOpen, "the right-hand opening leads to the active chest");
    }

    private async Task CheckLobbyLeversGrid()
    {
        var definition = GD.Load<RoomCatalog>("res://resources/stages/hotel_room_catalog.tres")
            .Rooms.Single(d => d.ScenePath == LobbyLeverPath);
        Check(definition.FloorTheme == "B" && definition.LayoutKind == RoomLayoutKind.Grid
            && definition.RoomType == RoomType.Challenge && definition.ChallengeKind == ChallengeKind.Puzzle,
            "B04 is the official vertical lobby puzzle");
        var stage = GD.Load<PackedScene>("res://scenes/Stage_test.tscn").Instantiate<StageTest>();
        stage.FloorTheme = definition.FloorTheme;
        stage.FloorWallSet = GD.Load<GridFloorWallSet>("res://resources/stages/floor_b_wall_set.tres");
        stage.RoomContentScenes = new() { GD.Load<PackedScene>(definition.ScenePath) };
        stage.HiddenRoomCount = 0;
        stage.LayoutSeed = 4959;
        stage.EnableBattleHUD = false;
        AddChild(stage);
        await Frames(430);
        var player = stage.GetNode<SamplePlayer>("World/MainCharacter");
        var room = stage.FindChildren("*", "", true, false).OfType<GridRoomContent>()
            .First(r => r.SceneFilePath == LobbyLeverPath);
        var chest = room.GetChildren().OfType<RewardChest>().Single();
        var access = (MultiLeverChestAccess)chest.AccessPolicy!;
        var belts = LobbyBelts(room);
        Check(room.GetParent() is GridRoomTemplate && access.Scope?.GetParent() == room.GetParent()
            && access.Levers.Count == 4 && belts.Length == 18
            && access.Levers.Cast<Node2D>().Concat(belts).All(n => RoomScope2D.TryResolveMember(n, out var scope) && scope == access.Scope),
            "grid B04 uses a single template scope for all four levers and 18 belts");
        var sensor = GroundContactSensor.For(player)!;
        async Task CheckTravel(TransBelt[] lane, Vector2 direction)
        {
            foreach (var belt in lane)
            {
                var center = BeltBounds(belt).GetCenter();
                player.GlobalPosition = center;
                await Frames(6);
                Check(belt.Motion.Normalized().IsEqualApprox(direction)
                    && (player.GlobalPosition - center).Dot(direction) > 40, $"{belt.Name} carries the player {direction}");
            }
            // 从接缝前 3 个物理帧的位置出发，6 帧后应恰好走到另一段内，不能卡住或叠加位移。
            var step = direction * (700f / Engine.PhysicsTicksPerSecond);
            async Task CrossSeam(Vector2 seam, string label)
            {
                var origin = seam - 3 * step;
                player.GlobalPosition += origin - sensor.GroundPosition;
                float maxError = 0;
                for (int frame = 1; frame <= 6; frame++)
                {
                    await Frames();
                    maxError = Mathf.Max(maxError, sensor.GroundPosition.DistanceTo(origin + frame * step));
                }
                Check(maxError < 1, $"uniform motion across {label} in direction {direction}, max error {maxError:0.00}px");
            }
            foreach (var row in LobbyRows(lane, direction))
                foreach (var (a, b) in row.Zip(row.Skip(1)))
                    await CrossSeam((BeltBounds(a).End + BeltBounds(b).Position) * .5f, $"{a.Name}/{b.Name}");
            // 让脚点精确落在两排共同边界，沿中线经过四块带相接处。
            if (direction.X != 0) await CrossSeam(LaneBounds(lane).GetCenter(), "horizontal double-row centerline");
        }
        var start = player.GlobalPosition;
        // 只输入上下走位，横向位移应始终等于带速，包括角色从一排走到另一排的那一帧。
        foreach (var (index, action, sign) in new[] { (1, "move_back", 1), (2, "move_forward", -1) })
        {
            var middle = LaneBounds(LobbyLane(belts, access.Levers[index])).GetCenter();
            float dx = LobbyInitialDirections[index].X * 700f / Engine.PhysicsTicksPerSecond;
            var origin = middle - new Vector2(6 * dx, 25 * sign);
            player.GlobalPosition += origin - sensor.GroundPosition;
            float maxError = 0;
            Input.ActionPress(action);
            try
            {
                for (int frame = 1; frame <= 12; frame++)
                {
                    await Frames();
                    maxError = Mathf.Max(maxError, Mathf.Abs(sensor.GroundPosition.X - origin.X - frame * dx));
                }
            }
            finally { Input.ActionRelease(action); }
            Check((sensor.GroundPosition.Y - middle.Y) * sign > 0 && maxError < 1,
                $"changing rows with {action} preserves carry speed, max error {maxError:0.00}px");
            player.GlobalPosition = start;
            await Frames(12);
        }
        var run = new RunSession(0);
        var first = GD.Load<StageConfig>("res://resources/stages/stage_1a.tres");
        Check(run.EnterFloor(first), "first-floor completion starts pending");
        using (new FirstFloorProgress(run, player, new[] { ((Node)room, definition.RoomType) }))
        {
            // 分别取样四面实际位移，同时确认只有东侧能直接走进箱区。
            for (int i = 0; i < access.Levers.Count; i++)
            {
                var lever = access.Levers[i];
                var lane = LobbyLane(belts, lever);
                var center = LaneBounds(lane).GetCenter();
                var transform = player.GlobalTransform;
                transform.Origin = center;
                var toChest = chest.GlobalPosition - center;
                Check(player.TestMove(transform, toChest.LimitLength(toChest.Length() - 280)) == (i != 3),
                    $"approach from the lane at {lever.Name} is {(i == 3 ? "open" : "blocked by a divider")}");
                await CheckTravel(lane, LobbyInitialDirections[i]);
                player.GlobalPosition = lever.GlobalPosition + (i < 2 ? Vector2.Down : Vector2.Up) * 230;
                await Frames(5);
                Check(lever.CanInteract(player), "grid player can reach " + lever.Name);
                await Tap(lever.ActionName);
                await CheckTravel(lane, -LobbyInitialDirections[i]);
            }
            player.GlobalPosition = start;
            await Frames(5);
            Check(access.WindowOpen && !chest.TryUnlockAndOpen(player) && run.EnterFloor(first),
                "four levers alone grant no first-floor credit or remote payout");
            player.GlobalPosition = chest.GlobalPosition + Vector2.Down * 155;
            await Frames(5);
            await Tap(chest.ActionName);
            await Until(() => chest.IsOpened);
            Check(run.Finish(RunOutcome.NotCleared, false, 10).EffectiveFloor == 1,
                "opening the four-lever lobby chest counts as first-floor completion");
            foreach (var belt in belts)
            {
                var center = BeltBounds(belt).GetCenter();
                player.GlobalPosition = center;
                await Frames(6);
                Check(belt.Motion.IsZeroApprox() && player.GlobalPosition.IsEqualApprox(center),
                    $"retiring the levers stops {belt.Name}");
            }
        }
        stage.QueueFree();
        await Frames(6);
        Check(!IsInstanceValid(access) && !IsInstanceValid(room), "grid unload frees the lobby puzzle");
    }
}
