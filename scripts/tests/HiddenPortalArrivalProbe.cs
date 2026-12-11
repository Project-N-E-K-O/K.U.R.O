using System.Threading.Tasks;
using Godot;
using Kuros.Environments;
using Kuros.Systems.Cutscene;

public partial class HiddenPortalProbe
{
    private async Task PrepareDeparture(Fixture f)
    {
        // Create复用正式脚部Shape；还原正式角色根节点的缩放，不修改罐体或作者锚点。
        f.Player.Scale = Vector2.One * .33f;
        f.Target.ArrivalRevealHold = .4f;
        f.Player.GlobalPosition = f.Source.GetNode<CollisionShape2D>("InteractArea/CollisionShape2D").GlobalPosition;
        await Settle();
        Check(f.Source.CanInteract(f.Player), "current authored interaction area accepts the actual scaled feet");
        f.Source.Interact(f.Player);
        f.Player.GlobalPosition = Pod(f.Source).LiftShape.GlobalPosition + new Vector2(0, 600);
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Rising, "stepping off the cover allows departure preparation");
        Pod(f.Source).Timeline.Advance(2);
        await Until(() => f.Source.Phase == HiddenRoomPortal.PortalPhase.Ready, "departure pod opens");
    }

    private async Task CommitArrival(Fixture f)
    {
        await Enter(f);
        Pod(f.Source).Timeline.Advance(2);
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalRising, "destination begins up after source down");
        Check(!f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Disabled && f.Cutscene.IsPlaying,
            "player remains hidden and frozen while destination rises");
        Check(f.Player.GlobalPosition == f.Target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition,
            "arrival preserves the authored safe landing outside the cabin");
        Check(f.Source.IsTransferring && f.Target.IsTransferring && !f.Companion.Visible,
            "both ends and the companion remain reserved during arrival");
    }

    private async Task CompleteArrival(Fixture f, bool companionVisible)
    {
        Pod(f.Target).Timeline.Advance(.2); await Frame();
        Check(!f.Player.Visible && f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalRising,
            "partial up frames cannot reveal the player");
        Pod(f.Target).Timeline.Advance(2);
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalReveal, "up completion reveals arrival");
        Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && !f.Cutscene.IsPlaying,
            "player immediately regains control when destination up reveals arrival");
        Check(f.Companion.Visible == companionVisible && f.Companion.ProcessMode == ProcessModeEnum.Always,
            "companion immediately restores its prior visibility and process mode");
        var landing = f.Player.GlobalPosition;
        f.Player.Velocity = new Vector2(80, 0);
        f.Player.MoveAndCollide(new Vector2(40, 0)); await Settle();
        Check(f.Player.GlobalPosition.X > landing.X + 30 && f.Player.Velocity.X == 80,
            "player can physically move during arrival hold without being snapped back");
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalSinking, "arrival hold proceeds to down");
        Check(f.Player.Visible && f.Source.IsTransferring && f.Target.IsTransferring,
            "destination down keeps the visible player and both reservations");
        Check(!f.Cutscene.IsPlaying && f.Player.ProcessMode == ProcessModeEnum.Always,
            "destination down runs independently of cutscene control");
        Pod(f.Target).Timeline.Advance(2);
        await Until(() => !f.Target.IsTransferring, "destination down releases its reservation");
        Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always
            && f.Companion.Visible == companionVisible && f.Companion.ProcessMode == ProcessModeEnum.Always,
            "completion restores original player and companion process modes");
        Check(!f.Source.IsTransferring && !f.Target.IsTransferring
            && f.Source.Phase == HiddenRoomPortal.PortalPhase.Hidden && f.Target.Phase == HiddenRoomPortal.PortalPhase.Hidden,
            "both ends finish in hidden idle and release the transaction");
        await ToSignal(GetTree().CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
        Check(!f.Cutscene.IsPlaying, "arrival cannot automatically bounce back");
    }

    private async Task ArrivalRules()
    {
        await DepartureSafetyRules();
        await DepartureHideTimingRules();
        var f = await Create(); await PrepareDeparture(f); await CommitArrival(f); await CompleteArrival(f, true);
        Check(f.Transfers == 1 && f.CommittedWhileHidden, "outbound transfer commits once while hidden");
        var back = new Fixture(f.Root, f.Player, f.Companion, f.Target, f.Source, f.Cutscene);
        int returns = 0; back.Source.Teleported += _ => returns++;
        await PrepareDeparture(back); await CommitArrival(back); await CompleteArrival(back, true);
        Check(returns == 1, "return transfer uses the same destination animation sequence");
        f.Root.Free(); await Frame();

        foreach (bool removeSource in new[] { false, true })
        {
            f = await Create(false); await PrepareDeparture(f); await CommitArrival(f);
            if (removeSource) f.Source.QueueFree(); else f.Target.QueueFree();
            await Until(() => !f.Cutscene.IsPlaying, "portal deletion interrupts arrival"); await Settle();
            Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && !f.Companion.Visible
                && f.Companion.ProcessMode == ProcessModeEnum.Always,
                "deleting either endpoint restores player and the originally hidden companion");
            var survivor = removeSource ? f.Target : f.Source;
            Check(!survivor.IsTransferring && survivor.Phase == HiddenRoomPortal.PortalPhase.Hidden,
                "arrival interruption releases and resets the surviving endpoint");
            f.Root.Free(); await Frame();
        }
        f = await Create(false); await PrepareDeparture(f); await CommitArrival(f);
        Pod(f.Target).Timeline.Stop();
        await Until(() => !f.Cutscene.IsPlaying, "stopped arrival animation times out");
        Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && !f.Target.IsTransferring
            && f.Target.Phase == HiddenRoomPortal.PortalPhase.Hidden, "animation timeout cannot leave player hidden or portal busy");
        f.Root.Free(); await Frame();

        f = await Create(); await PrepareDeparture(f);
        Block(f.Root, Cabin(f.Target));
        f.Player.GlobalPosition = Cabin(f.Source); await Settle();
        Check(!f.Cutscene.IsPlaying && f.Player.Visible && !f.Source.IsTransferring && f.Transfers == 0,
            "blocked destination cover refuses departure without hiding the player");
        f.Root.Free(); await Frame();

        f = await Create(); await PrepareDeparture(f);
        f.Target.GetNode<Marker2D>("ArrivalPoint").GlobalPosition = Pod(f.Target).LiftShape.GlobalPosition + new Vector2(175, 0);
        f.Player.GlobalPosition = Cabin(f.Source); await Settle();
        Check(!f.Cutscene.IsPlaying && f.Player.Visible && !f.Source.IsTransferring && f.Transfers == 0,
            "landing inside a future lift collider refuses departure even while that collider is disabled");
        f.Target.LandingSearchRings = 4;
        f.Player.GlobalPosition += new Vector2(0, 600); await Settle();
        await Enter(f); Pod(f.Source).Timeline.Advance(2);
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalRising, "unsafe authored landing finds a bounded safe fallback");
        var body = f.Player.GetNode<CollisionShape2D>("CollisionShape2D");
        Check(!(body.GlobalTransform * body.Shape.GetRect()).Intersects(Pod(f.Target).LiftShape.GlobalTransform * Pod(f.Target).LiftShape.Shape.GetRect(), true),
            "safe fallback keeps the player's body clear of the rising destination");
        await CompleteArrival(f, true); f.Root.Free(); await Frame();

        f = await Create(); await PrepareDeparture(f); await CommitArrival(f);
        Pod(f.Target).Timeline.Advance(2);
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalReveal, "concurrent test reaches controllable arrival");
        var next = f.Cutscene.PlayCutscene(new CutsceneSequence { SequenceId = "arrival_tail_next_cutscene",
            DisablePlayerInput = true, HidePlayer = true, Steps = new() { new WaitStep { Duration = 1.5f } } });
        await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalSinking, "old portal continues down during another cutscene");
        Pod(f.Target).Timeline.Advance(2);
        await Until(() => !f.Target.IsTransferring, "old portal releases its own reservation during another cutscene");
        Check(!next.IsCompleted && f.Cutscene.IsPlaying && !f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Disabled,
            "old arrival cleanup cannot release or reveal a player owned by a newer cutscene");
        await next;
        Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always,
            "the newer cutscene retains responsibility for restoring player control");
        f.Root.Free(); await Frame();

        foreach (bool removeSource in new[] { false, true })
        {
            f = await Create(); await PrepareDeparture(f); await CommitArrival(f);
            Pod(f.Target).Timeline.Advance(2);
            await Until(() => f.Target.Phase == HiddenRoomPortal.PortalPhase.ArrivalReveal, "deletion test reaches controllable arrival");
            f.Player.MoveAndCollide(new Vector2(40, 0)); var position = f.Player.GlobalPosition;
            if (removeSource) f.Source.QueueFree(); else f.Target.QueueFree();
            var survivor = removeSource ? f.Target : f.Source;
            await Until(() => !survivor.IsTransferring && survivor.Phase == HiddenRoomPortal.PortalPhase.Hidden,
                "deleting either portal during the tail resets the surviving endpoint");
            Check(f.Player.Visible && f.Player.ProcessMode == ProcessModeEnum.Always && !f.Cutscene.IsPlaying
                && f.Player.GlobalPosition == position,
                "tail cancellation preserves the player's restored control and new position");
            f.Root.Free(); await Frame();
        }
    }
}
