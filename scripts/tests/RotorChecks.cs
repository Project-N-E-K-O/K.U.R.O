using Godot;
using Kuros.Environments;
using System.Linq;
using System.Threading.Tasks;

public partial class PitChallengeProbe
{
    private async Task CheckRotor()
    {
        var room = (RotorRoom)Trial.Room;
        var arm = room.Arm;
        var chest = room.Chest;
        var access = (RotorChestAccess)chest.AccessPolicy!;
        Check(room.Scope == Trial.Scope && room.Tracking && !room.RearOpen && !chest.TryUnlockAndOpen(Player)
            && !room.Dispatch!.CanUse(Trial.Companion), "front sensor tracks the player and rejects remote opening without cracking");
        Check(chest.GetChildren().OfType<StaticBody2D>().All(body => body.CollisionLayer == 0 && body.CollisionMask == 0),
            "the moving chest cannot shove a player against the hub");
        await Views("rotor");
        bool withDesk = OS.GetCmdlineUserArgs().Contains("--rotor-desk");
        var deskScene = GD.Load<PackedScene>("res://scenes/items/Furniture_D_tableOfficeB.tscn");
        async Task PlaceDesk()
        {
            var table = deskScene.Instantiate<Kuros.Items.World.RigidBodyWorldItemEntity>();
            table.Position = arm.Position + new Vector2(-460, -140);
            room.AddChild(table);
            float initialHp = table.CurrentHP;
            float start = arm.Pivot.RotationDegrees;
            await Frames(9);
            Check(Mathf.Abs(arm.Pivot.RotationDegrees - start) > 2, "desk rebounds even with player directly in front");
            Check(table.CurrentHP == initialHp - 10, "overlapping desk takes one contact hit during the first rebound");
            Save("rotor-desk");
        }
        if (Rendered)
        {
            if (withDesk)
            {
                await PlaceDesk();
                return;
            }
            Player.GlobalPosition = arm.GlobalPosition + Vector2.Down * 1100;
            int eighthTurn = Mathf.RoundToInt(45 / arm.DegreesPerSecond * Engine.PhysicsTicksPerSecond);
            await Frames(eighthTurn);
            Save("rotor-diagonal");
            await Frames(eighthTurn + 2);
            Save("rotor-vertical");
            await CheckRotorSideHit(arm);
            return;
        }

        var originalRadius = arm.Radius;
        var originalAngle = arm.RearSector.HalfAngle;
        var standalone = GD.Load<PackedScene>("res://scenes/environments/rotor_arm.tscn").Instantiate<RotorArm>();
        standalone.Position = Vector2.Left * room.Scope.Bounds.Size.X * 2;
        standalone.Rotation = .4f;
        standalone.Scale = new Vector2(1.3f, .8f);
        standalone.Radius = 900;
        standalone.DegreesPerSecond = 60;
        standalone.InnerSpeedMultiplier = 1;
        AddChild(standalone);
        var axle = standalone.FindChildren("*", "StaticBody2D", true, false).OfType<StaticBody2D>().Single();
        var fixedTransform = axle.GlobalTransform;
        standalone.Pivot.Name = "Drive";
        standalone.RearSector.HalfAngle = 25;
        standalone.Track(standalone.ToGlobal(Vector2.Down * 900), .5);
        Check(axle.GlobalTransform != fixedTransform && axle.GlobalTransform == standalone.Pivot.GlobalTransform
            && axle.GetChildren().OfType<CollisionShape2D>().Single().Shape is RectangleShape2D && Mathf.IsEqualApprox(standalone.Pivot.RotationDegrees, -30)
            && standalone.Dock.Position == Vector2.Right * 900 && standalone.Visual.Scale == Vector2.One
            && standalone.Visual.Material == null && ((RectangleShape2D)standalone.Bar.Shape).Size.X == 2100
            && arm.Radius == originalRadius && arm.RearSector.HalfAngle == originalAngle,
            "rotating preserves the arm length, dock radius and collision size independently");
        Vector2 AtAngle(float degrees) => standalone.Pivot.ToGlobal(Vector2.FromAngle(Mathf.DegToRad(degrees)) * 900);
        Check(standalone.RearSector.Contains(AtAngle(24)) && standalone.RearSector.Contains(AtAngle(-24))
            && !standalone.RearSector.Contains(AtAngle(26)) && !standalone.RearSector.Contains(AtAngle(-26))
            && !standalone.RearSector.Contains(AtAngle(180)), "rear sector follows the scaled pivot on both edges");
        standalone.InnerSpeedMultiplier = 1.5f;
        standalone.InnerSpeedRadius = 400;
        standalone.Track(standalone.Pivot.ToGlobal(Vector2.Up * 400), .25);
        Check(Mathf.IsEqualApprox(standalone.Pivot.RotationDegrees, -7.5f),
            "a scaled arm uses its local radius and its own speed multiplier");
        float TurnOutside()
        {
            var angle = standalone.Pivot.RotationDegrees;
            standalone.Track(standalone.Pivot.ToGlobal(Vector2.Up * 1300), .25);
            return standalone.Pivot.RotationDegrees - angle;
        }
        standalone.TrackingDeceleration = 40;
        Check(Mathf.Abs(TurnOutside() - 20) < .001f, "custom deceleration reduces 90 to 80 deg/s in a quarter second");
        standalone.SetIndicators(false, false);
        Check(Mathf.Abs(TurnOutside() - 15) < .001f, "stopping clears residual tracking speed");
        standalone.Track(standalone.Pivot.ToGlobal(Vector2.Up * 300), .25);
        standalone.TrackingDeceleration = 0;
        Check(Mathf.Abs(TurnOutside() - 15) < .001f, "zero deceleration disables inertia");
        standalone.QueueFree();

        var probe = GD.Load<PackedScene>(arm.SceneFilePath).Instantiate<RotorArm>();
        probe.Position = Vector2.Right * room.Scope.Bounds.Size.X * 3;
        probe.DegreesPerSecond = 90;
        probe.InnerSpeedMultiplier = 1;
        AddChild(probe);
        float MeasureOvershoot(float speed, int fps)
        {
            probe.SetIndicators(false, false);
            probe.Pivot.Rotation = 0;
            probe.DegreesPerSecond = speed;
            var target = probe.ToGlobal(Vector2.Down * 1200);
            float beyond = 0;
            for (int i = 0; i < fps * 2; i++)
            {
                probe.Track(target, 1.0 / fps);
                beyond = Mathf.Max(beyond, -90 - probe.Pivot.RotationDegrees);
            }
            Check(Mathf.IsEqualApprox(probe.Pivot.RotationDegrees, -90), "overshoot settles on the stationary player");
            return beyond;
        }
        var fast = MeasureOvershoot(150, 60);
        var slow = MeasureOvershoot(90, 60);
        Check(fast > slow && slow > 1, $"faster tracking carries farther past the target ({fast:F2} vs {slow:F2} deg)");
        var duration = probe.ReturnDuration;
        Check(Mathf.Abs(MeasureOvershoot(150, 120) - fast) < .1f, "return arc is stable at 60 and 120 ticks");
        probe.ReturnDuration = duration * .5f;
        float shorter = MeasureOvershoot(150, 60);
        Check(shorter > 0 && shorter < fast, $"shorter return reduces overshoot to {shorter:F2} deg");
        probe.ReturnDuration = 0;
        Check(MeasureOvershoot(90, 60) < .001f, "zero return duration stops on target");
        probe.ReturnDuration = duration;
        probe.Pivot.Rotation = 0;
        var chair = GD.Load<PackedScene>("res://scenes/items/Furniture_D_chairOfficeC.tscn")
            .Instantiate<Kuros.Items.World.RigidBodyWorldItemEntity>();
        chair.Position = probe.Position + new Vector2(620, -475);
        AddChild(chair);
        await Frames(6);
        float hp = chair.CurrentHP;
        int rebounds = 0;
        bool backing = false;
        for (int i = 0; i < 100; i++)
        {
            float before = probe.Pivot.Rotation;
            probe.Track(probe.GlobalPosition + Vector2.Down * 1200, 1.0 / 60);
            bool reverse = probe.Pivot.Rotation > before;
            if (reverse && !backing) rebounds++;
            backing = reverse;
            await Frames();
        }
        Check(rebounds >= 2 && probe.Pivot.RotationDegrees > -35 && chair.CurrentHP == hp,
            "office chair repeatedly stops and rebounds the bar without damage");
        chair.QueueFree();
        await Frames(3);
        void ResumeTracking()
        {
            var target = probe.GlobalPosition + Vector2.Down * 1200;
            float lowest = probe.Pivot.RotationDegrees;
            for (int i = 0; i < 90; i++)
            {
                probe.Track(target, 1.0 / 60);
                lowest = Mathf.Min(lowest, probe.Pivot.RotationDegrees);
            }
            Check(lowest < -90, "the released arm crosses the target within 90 frames");
            for (int i = 0; i < Mathf.CeilToInt(probe.ReturnDuration * 60); i++) probe.Track(target, 1.0 / 60);
        }
        ResumeTracking();
        Check(Mathf.IsEqualApprox(probe.Pivot.RotationDegrees, -90), "tracking resumes after removing furniture");
        probe.Pivot.Rotation = 0;
        var desk = deskScene.Instantiate<Kuros.Items.World.RigidBodyWorldItemEntity>();
        desk.Position = probe.Position + new Vector2(-560, -140);
        AddChild(desk);
        await Frames(6);
        hp = desk.CurrentHP;
        rebounds = 0;
        backing = false;
        float peak = 0, minimum = 0;
        for (int i = 0; i < 75; i++)
        {
            float before = probe.Pivot.Rotation;
            probe.Track(probe.GlobalPosition + Vector2.Down * 1200, 1.0 / 60);
            bool reverse = probe.Pivot.Rotation > before;
            if (reverse && !backing) rebounds++;
            backing = reverse;
            peak = Mathf.Max(peak, probe.Pivot.RotationDegrees);
            minimum = Mathf.Min(minimum, probe.Pivot.RotationDegrees);
            await Frames();
        }
        Check(rebounds >= 2 && peak > 3 && minimum >= -.01f && desk.CurrentHP == hp,
            $"desk placed across the sensor rebounds without drift or damage (rebounds={rebounds}, range={minimum}..{peak})");
        desk.QueueFree();
        await Frames(3);
        ResumeTracking();
        Check(Mathf.IsEqualApprox(probe.Pivot.RotationDegrees, -90), "removing an overlapping desk releases tracking");
        probe.QueueFree();

        var entry = Player.GlobalPosition;
        var pivot = arm.GlobalPosition;
        var visit = access.CompanionWindow;
        async Task<float> TrackingRate(float distance, float towardDock = 0)
        {
            float before = arm.Pivot.Rotation;
            ulong frame = Engine.GetPhysicsFrames();
            for (int i = 0; i < 4; i++)
            {
                Player.GlobalPosition = arm.Pivot.ToGlobal(new Vector2(towardDock, distance));
                await Frames();
            }
            return Mathf.RadToDeg(before - arm.Pivot.Rotation) * Engine.PhysicsTicksPerSecond / (Engine.GetPhysicsFrames() - frame);
        }
        var outer = await TrackingRate(1100);
        var middle = await TrackingRate(575);
        var inner = await TrackingRate(300);
        var capped = await TrackingRate(245);
        var halfway = await TrackingRate(245, arm.Radius / 2);
        var atChest = await TrackingRate(245, arm.Radius);
        var slowing = await TrackingRate(245, 1100);
        var later = await TrackingRate(245, 1100);
        var resumed = await TrackingRate(245);
        Check(atChest > slowing && slowing > later && later > outer && Mathf.Abs(resumed - capped) < .001f,
            $"only deceleration has inertia ({atChest:F1} -> {slowing:F1} -> {later:F1} -> {resumed:F1} deg/s)");
        Player.GlobalPosition = arm.Pivot.ToGlobal(Vector2.Down * 1100);
        float coast = arm.TrackingDeceleration > 0 ? (capped - outer) / arm.TrackingDeceleration : 0;
        await Frames(Mathf.CeilToInt(coast * Engine.PhysicsTicksPerSecond) + 1);
        var backOutside = await TrackingRate(245, 1100);
        // 四帧的转角差换算为每秒读数时会放大单精度舍入误差。
        static bool SameRate(float a, float b) => Mathf.Abs(a - b) < .001f;
        Check(SameRate(outer, arm.DegreesPerSecond) && middle > outer && middle < inner
            && SameRate(inner, arm.DegreesPerSecond * arm.InnerSpeedMultiplier)
            && SameRate(capped, inner) && SameRate(backOutside, outer),
            $"tracking speeds up toward the hub, caps and resets outside ({outer:F1}, {middle:F1}, {inner:F1}, {capped:F1}, {backOutside:F1} deg/s)");
        Check(SameRate(halfway, capped) && SameRate(atChest, capped),
            $"passing the hub toward the chest maintains speed ({capped}, {halfway}, {atChest} deg/s)");
        Player.GlobalPosition = entry;
        int turnaround = Mathf.CeilToInt((180 / arm.DegreesPerSecond + arm.ReturnDuration) * Engine.PhysicsTicksPerSecond);
        await Until(() => Mathf.IsZeroApprox(arm.Pivot.Rotation), turnaround);
        Player.GlobalPosition = pivot + Vector2.Down * arm.Radius;
        await Frames(5);
        Check(arm.Pivot.Rotation < 0 && arm.Pivot.Rotation > -Mathf.Pi / 4
            && chest.GlobalPosition.IsEqualApprox(arm.Dock.GlobalPosition + room.ChestOffset)
            && Mathf.IsZeroApprox(chest.GlobalRotation), "limited turn follows the player and keeps the chest upright");
        var copy = GD.Load<PackedScene>(room.SceneFilePath).Instantiate<RotorRoom>();
        copy.Name = "RotatedAnnex";
        copy.Position = Vector2.Right * room.Scope.Bounds.Size.X * 2;
        copy.Rotation = .31f;
        AddChild(copy);
        copy.Arm.Name = "Turntable";
        var companionEntry = Trial.Companion.GlobalPosition;
        Player.GlobalPosition = copy.Arm.Pivot.ToGlobal(Vector2.Down * copy.Arm.Radius);
        await Frames(3);
        var stopped = arm.Pivot.Rotation;
        await Frames(4);
        Check(!room.Tracking && arm.Pivot.Rotation == stopped && access.CompanionWindow == null && !access.CanUnlock(Player),
            "leaving the room suspends both tracking and chest access");
        var expectedChest = copy.Arm.Dock.GlobalPosition + copy.GlobalTransform.BasisXform(copy.ChestOffset);
        Check(copy.Player == Player && copy.Tracking && copy.Arm.Pivot.Rotation < 0
            && copy.Chest.GlobalPosition.IsEqualApprox(expectedChest),
            $"a rotated instance binds only its own visitor and dock (player={copy.Player == Player}, tracking={copy.Tracking}, angle={copy.Arm.Pivot.RotationDegrees}, chest={copy.Chest.GlobalPosition}, expected={expectedChest})");
        Player.GlobalPosition = entry;
        Trial.Companion.GlobalPosition = companionEntry;
        copy.QueueFree();
        await Frames(12);
        Check(!IsInstanceValid(copy) && room.Tracking && visit.HasValue && access.CompanionWindow > visit && !chest.IsUnlocked,
            "return starts a fresh visit without redeeming the old order");

        // 正面被长杆挡住，先向下绕过杆身，再从尾端接近宝箱。
        var health = Player.CurrentHealth;
        var front = arm.Bar.GlobalPosition.X - ((RectangleShape2D)arm.Bar.Shape).Size.X / 2;
        await Run("move_right", () => Player.GlobalPosition.X >= front - 90, 180);
        float contactX = Player.GlobalPosition.X;
        Input.ActionPress("move_right");
        await Frames(12);
        Input.ActionRelease("move_right");
        Check(Player.GlobalPosition.X < front && Player.CurrentHealth == health - 10,
            $"red end blocks the player and deals one hit (HP {health} -> {Player.CurrentHealth})");
        Check(contactX - Player.GlobalPosition.X > 100,
            $"red end knocks the player back against held input ({contactX - Player.GlobalPosition.X:F1} px)");
        if (withDesk)
        {
            // 强击退后先跑回红端外侧，再放桌子，避免从房间边缘开始计挡杆时间。
            await Run("move_right", () => Player.GlobalPosition.X >= front - 140);
            await PlaceDesk();
            await Run("move_back", () => Player.GlobalPosition.Y >= pivot.Y + 420);
            await Run("move_right", () => Player.GlobalPosition.X >= pivot.X + 420);
        }
        else
        {
            // 无家具时从探头外侧沿圆周跑，追近蓝端再切向宝箱。直穿中线会被杆身挡住。
            float orbit = ((RectangleShape2D)arm.Bar.Shape).Size.X / 2 + 282;
            Input.ActionPress("run");
            try
            {
                await Until(() =>
                {
                    var radial = Player.GlobalPosition - pivot;
                    if (Mathf.Abs(radial.AngleTo(arm.Dock.GlobalPosition - pivot)) < .06f) return true;
                    var move = (radial.Normalized().Rotated(-.2f) * orbit - radial).Normalized();
                    Input.ActionPress("move_right", Mathf.Max(0, move.X));
                    Input.ActionPress("move_left", Mathf.Max(0, -move.X));
                    Input.ActionPress("move_back", Mathf.Max(0, move.Y));
                    Input.ActionPress("move_forward", Mathf.Max(0, -move.Y));
                    return false;
                }, 1200);
            }
            finally
            {
                foreach (var action in new[] { "move_right", "move_left", "move_back", "move_forward", "run" })
                    Input.ActionRelease(action);
            }
        }
        Input.ActionPress("run");
        try
        {
            await Until(() =>
            {
                if (chest.CanInteract(Player)) return true;
                var delta = chest.GlobalPosition - Player.GlobalPosition;
                Steer("move_right", delta.X > 30);
                Steer("move_left", delta.X < -30);
                Steer("move_back", delta.Y > 30);
                Steer("move_forward", delta.Y < -30);
                return false;
            }, 180);
        }
        finally
        {
            foreach (var action in new[] { "move_right", "move_left", "move_back", "move_forward", "run" })
                Input.ActionRelease(action);
        }
        Check(room.RearOpen && room.Tracking, "running past the axle reaches the rear of the rotating arm");
        await Tap(chest.ActionName);
        await Until(() => chest.IsOpened);
        var end = chest.GlobalPosition;
        await Frames(8);
        Check(!room.Tracking && !room.RearOpen && chest.GlobalPosition == end && !chest.TryUnlockAndOpen(Player),
            "opening stops the arm and prevents another payout");
        var stoppedDesk = deskScene.Instantiate<Kuros.Items.World.RigidBodyWorldItemEntity>();
        stoppedDesk.Position = arm.Position - Vector2.Down * 140;
        room.AddChild(stoppedDesk);
        float stoppedHp = stoppedDesk.CurrentHP;
        await Frames(55);
        Check(stoppedDesk.CurrentHP == stoppedHp, "opened rotor stops contact damage at the hub");

        _preview.Cracking.ButtonPressed = true;
        await Frames(10);
        var next = (RotorRoom)Trial.Room;
        var target = next.Dispatch!;
        Check(!IsInstanceValid(arm) && !IsInstanceValid(access) && next.Tracking
            && Trial.Companion.Tasks!.TryCommand(target.Kind, target: target) && !next.Chest.TryUnlockAndOpen(Player),
            "a fresh rotor accepts a cracking order only on its own chest");
        await Until(() => next.Chest.IsOpened, 480);
        Check(!next.Tracking && !next.Chest.IsInteractionAvailable(Player),
            "Yui reaches the rear and opens the chest while the player occupies the sensor");
        _preview.Cracking.ButtonPressed = false;
        await Frames(10);
        Check(!IsInstanceValid(target) && !Trial.Chest.IsUnlocked, "reset clears both the rotor and the companion order");
        await CheckRotorContacts((RotorRoom)Trial.Room, deskScene);

        static void Steer(string action, bool pressed)
        {
            if (pressed) Input.ActionPress(action);
            else Input.ActionRelease(action);
        }
    }

    private async Task CheckRotorSideHit(RotorArm arm)
    {
        var health = Player.CurrentHealth;
        arm.Pivot.RotationDegrees = -35;
        var start = arm.Pivot.ToGlobal(new Vector2(-400, 245));
        Player.GlobalPosition = start;
        await Until(() => Player.CurrentHealth < health, 12);
        var normal = arm.Pivot.GlobalTransform.Y.Normalized();
        Save("rotor-impact");
        await Frames(9);
        var push = Player.GlobalPosition - start;
        Check(Player.CurrentHealth == health - 10 && push.Dot(normal) > 120 && Mathf.Abs(push.Cross(normal)) < 40,
            $"rotating side pushes across the bar on a single hit (normal {push.Dot(normal):F1}, along bar {push.Cross(normal):F1} px)");
        Save("rotor-knockback");
    }

    private async Task CheckRotorContacts(RotorRoom room, PackedScene deskScene)
    {
        var arm = room.Arm;
        var hit = arm.HitArea!;
        hit.Name = "Sweep";
        var bar = (RectangleShape2D)arm.Bar.Shape;
        Check(hit.ContactShape.Shape is RectangleShape2D rectangle && rectangle.Size == new Vector2(1320, 364)
            && hit.ContactShape.Position == new Vector2(-220, 0) && hit.GlobalTransform == arm.Pivot.GlobalTransform,
            "the authored damage rectangle follows the arm and leaves the chest clear");

        var entry = Player.GlobalPosition;
        var immunities = Player.ActiveImmunities;
        var hpBefore = Player.CurrentHealth;
        var front = arm.Pivot.ToGlobal(Vector2.Left * (bar.Size.X / 2 + 60));
        Player.ActiveImmunities |= Kuros.Core.ImmunityFlags.ForcedMovement;
        Player.GlobalPosition = front;
        await Frames(12);
        Check(Player.CurrentHealth == hpBefore - 10 && Player.GlobalPosition.DistanceTo(front) < 1,
            "forced movement immunity blocks knockback while allowing contact damage");
        Player.ActiveImmunities = immunities;
        Player.GlobalPosition = entry;
        await Frames(55);
        await CheckRotorSideHit(arm);
        await Frames(Mathf.CeilToInt(hit.KnockbackDuration * Engine.PhysicsTicksPerSecond));
        Player.GlobalPosition = entry;
        await Until(() => Mathf.IsZeroApprox(arm.Pivot.Rotation));
        await Frames(55);

        var desk = deskScene.Instantiate<Kuros.Items.World.RigidBodyWorldItemEntity>();
        desk.Position = arm.Position + new Vector2(-420, -140);
        room.AddChild(desk);
        var chair = GD.Load<PackedScene>("res://scenes/items/Furniture_D_chairOfficeC.tscn")
            .Instantiate<Kuros.Items.World.RigidBodyWorldItemEntity>();
        chair.Position = arm.Position + new Vector2(490, -65);
        room.AddChild(chair);
        var health = Player.CurrentHealth;
        var hp = desk.CurrentHP;
        var chairHp = chair.CurrentHP;
        // 站在宝箱台外沿，避开家具回弹时实体长边扫过的区域。
        Player.GlobalPosition = arm.Pivot.ToGlobal(Vector2.Right * (bar.Size.X / 2 + 60));
        var blueContact = Player.GlobalPosition;
        await Frames(9);
        Check(Player.CurrentHealth == health && desk.CurrentHP == hp - 10 && chair.CurrentHP == chairHp - 10,
            $"blue dock stays safe while the red strips damage both items ({Player.CurrentHealth}, {desk.CurrentHP}, {chair.CurrentHP})");
        Check(Player.GlobalPosition.DistanceTo(blueContact) < 1, "the blue dock does not knock the player away");
        await Frames(22);
        Check(desk.CurrentHP == hp - 10 && chair.CurrentHP == chairHp - 10,
            "repeated rebounds respect the same receiver's cooldown");
        await Frames(25);
        Check(desk.CurrentHP == hp - 20 && (!IsInstanceValid(chair) || chair.CurrentHP == 0),
            "sustained contact breaks a chair and takes a second hit from the desk");
        Player.GlobalPosition = entry + Vector2.Right * room.Scope.Bounds.Size.X * 2;
        await Frames(60);
        Check(!room.Tracking && desk.CurrentHP == hp - 20, "leaving the room stops furniture damage");
        Player.GlobalPosition = entry;
        await Frames(8);
        Check(room.Tracking && desk.CurrentHP == hp - 30, "return reactivates only this room's contact area");
    }
}
