using System.Threading.Tasks;
using Godot;
using Kuros.Environments;

public partial class HiddenPortalProbe
{
    private static StaticBody2D BlockCover(Fixture f, HiddenRoomPortal portal)
    {
        // 挡住升起占地的一侧，保留玩家可实际进入的中央通路。
        var block = Block(f.Root, Pod(portal).LiftShape.GlobalPosition + new Vector2(150, 0));
        ((RectangleShape2D)block.GetChild<CollisionShape2D>(0).Shape).Size = new Vector2(60, 40);
        return block;
    }

    private async Task WaitAtBlockedDeparture(Fixture f)
    {
        f.Player.GlobalPosition = Cabin(f.Source);
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.DepartureBlocked, "entering detects a blocked departure");
        Check(Pod(f.Source).ObstructionWarning.Visible && Pod(f.Source).ObstructionWarning.IsPlaying()
            && f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && !f.Cutscene.IsPlaying
            && !f.Source.IsTransferring && !f.Target.IsTransferring,
            "blocked entry flashes Warming while retaining control and reserving neither endpoint");
    }

    private async Task FinishStartedDeparture(Fixture f)
    {
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Sinking, "clearance automatically resumes entry without another keypress");
        Check(!Pod(f.Source).ObstructionWarning.Visible, "successful departure immediately stops the clearance warning");
        Pod(f.Source).Timeline.Advance(2);
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalRising, "clear path retains the full arrival animation");
        await CompleteArrival(f, true);
    }

    private async Task DepartureSafetyRules()
    {
        var f = await Create();
        for (int direction = 0; direction < 2; direction++)
        {
            await PrepareDeparture(f);
            var blocker = BlockCover(f, f.Source); await Settle();
            await Until(() => Pod(f.Source).ObstructionWarning.Visible, "open pod detects furniture before the player enters");
            Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready && !f.Cutscene.IsPlaying
                && Pod(f.Source).ObstructionWarning.IsPlaying() && !f.Source.IsTransferring,
                "ready warning animates without starting or reserving a transfer");
            await WaitAtBlockedDeparture(f);
            f.Player.MoveAndCollide(new Vector2(0, 600));
            await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready, "leaving cabin cancels the pending request");
            Check(Pod(f.Source).ObstructionWarning.Visible && !f.Cutscene.IsPlaying,
                "leaving cancels the request while the independent obstruction warning remains");
            blocker.QueueFree(); await Settle();
            await Until(() => !Pod(f.Source).ObstructionWarning.Visible, "removing furniture clears the ready warning without entering");
            Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready && !f.Cutscene.IsPlaying,
                "clearing after departure cancellation cannot teleport a player who left");
            blocker = BlockCover(f, f.Source); await Settle();
            await WaitAtBlockedDeparture(f);
            blocker.QueueFree();
            await FinishStartedDeparture(f);
            Check(f.Player.GlobalPosition.DistanceTo(f.Target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition) > 20,
                "player movement after reveal remains available after guarded entry");
            if (direction == 0) f = new Fixture(f.Root, f.Player, f.Companion, f.Target, f.Source, f.Cutscene);
        }
        f.Root.Free(); await Frame();

        // 正式街机碰撞与显示层；玩家/同伴停在罐内本身不应被当作障碍。
        f = await Create(); await PrepareDeparture(f);
        f.Source.CanUseConnection = () => false; // 单独观察就绪提示，不提交入罐请求。
        f.Player.GlobalPosition = Cabin(f.Source);
        var companionBody = new CharacterBody2D { CollisionLayer = 4, CollisionMask = 0 };
        companionBody.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 20 } });
        companionBody.AddToGroup("companions"); f.Root.AddChild(companionBody);
        companionBody.GlobalPosition = Pod(f.Source).LiftShape.GlobalPosition + new Vector2(100, 0);
        await Settle();
        await Until(() => !Pod(f.Source).ObstructionWarning.Visible, "travelers alone do not trigger ready Warming");
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready && !f.Cutscene.IsPlaying,
            "player and companion occupancy preserves unblocked ready state");
        var arcade = GD.Load<PackedScene>("res://scenes/items/Furniture_C_arcadeMachineA.tscn").Instantiate<Node2D>();
        f.Root.AddChild(arcade);
        var rigid = arcade.GetNode<RigidBody2D>("RigidBody2D");
        rigid.Freeze = true; rigid.GlobalPosition = Pod(f.Source).LiftShape.GlobalPosition;
        await Until(() => Pod(f.Source).ObstructionWarning.Visible, "real arcade furniture activates ready Warming");
        Check(Pod(f.Source).ObstructionWarning.IsPlaying()
            && Pod(f.Source).ObstructionWarning.ZIndex > arcade.ZIndex + rigid.ZIndex,
            "real arcade warning animates on a higher layer than the furniture");
        rigid.GlobalPosition += new Vector2(1000, 0);
        await Until(() => !Pod(f.Source).ObstructionWarning.Visible, "moving the arcade away automatically clears Warming");
        Check(f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready && !f.Cutscene.IsPlaying,
            "moving furniture changes only the ready warning and never starts a transfer");
        f.Root.Free(); await Frame();

        // 第一次进入未知目标：即使落点安全，盖板被挡也不能直接跳过动画。
        f = await Create(); await PrepareDeparture(f);
        var targetBlock = BlockCover(f, f.Target); await Settle();
        await WaitAtBlockedDeparture(f);
        Check(f.Transfers == 0, "first arrival at a blocked unvisited destination cannot use return fallback");
        targetBlock.QueueFree(); await FinishStartedDeparture(f);
        f.Root.Free(); await Frame();

        f = await Create(); await PrepareDeparture(f);
        f.Source.LandingSearchRings = 0;
        var unsafeReturn = Block(f.Root, f.Source.GetNode<Marker2D>("ArrivalPoint").GlobalPosition);
        await Settle(); await WaitAtBlockedDeparture(f);
        Check(f.Transfers == 0 && f.Player.Visible,
            "outbound entry also refuses a blocked future return landing in the source room");
        unsafeReturn.QueueFree(); await FinishStartedDeparture(f);
        f.Root.Free(); await Frame();

        // 源端down期间新加障碍：提交前仍必须重新检测，恢复操作后继续等待清障。
        foreach (bool blockSource in new[] { true, false })
        {
            f = await Create(); await PrepareDeparture(f); await Enter(f);
            var block = BlockCover(f, blockSource ? f.Source : f.Target); await Settle();
            Pod(f.Source).Timeline.Advance(2);
            await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.DepartureBlocked && !f.Cutscene.IsPlaying,
                "commit-time obstruction rolls back to controllable Warming wait");
            Check(f.Transfers == 0 && f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always
                && Pod(f.Source).ObstructionWarning.Visible, "late source or destination obstruction cannot commit an unsafe transfer");
            block.QueueFree(); await FinishStartedDeparture(f);
            Check(f.Transfers == 1, "resumed transfer commits only once");
            f.Root.Free(); await Frame();
        }

        // 已在隐藏房：原端后来被家具挡住，返程仍能安全到达；落点也被挡时先等待。
        f = await Create(); await PrepareDeparture(f); await CommitArrival(f); await CompleteArrival(f, true);
        var original = f.Source;
        var returnBlock = BlockCover(f, original);
        original.LandingSearchRings = 0;
        var landingBlock = Block(f.Root, original.GetNode<Marker2D>("ArrivalPoint").GlobalPosition);
        var back = new Fixture(f.Root, f.Player, f.Companion, f.Target, original, f.Cutscene);
        int returned = 0; back.Source.Teleported += _ => returned++;
        await PrepareDeparture(back); await WaitAtBlockedDeparture(back);
        Check(returned == 0, "return fallback still refuses an obstructed safe landing");
        landingBlock.QueueFree();
        await Until(() => back.Source.Phase == HiddenRoomPortal.PortalPhase.Sinking, "freeing the landing resumes the blocked return");
        Pod(back.Source).Timeline.Advance(2);
        await Until(() => returned == 1 && !back.Cutscene.IsPlaying && !back.Source.IsTransferring, "visited destination uses emergency safe return");
        Check(GodotObject.IsInstanceValid(returnBlock) && back.Target.Phase == HiddenRoomPortal.PortalPhase.Hidden
            && Pod(back.Target).LiftShape.Disabled && back.Player.Visible && back.Player.ProcessMode == ProcessModeEnum.Always
            && back.Player.GlobalPosition == original.GetNode<Marker2D>("ArrivalPoint").GlobalPosition,
            "return bypasses only the obstructed destination animation, preserving furniture and restoring control");
        Check(!back.Target.IsTransferring, "emergency return releases both endpoints");
        f.Root.Free(); await Frame();
    }
}
