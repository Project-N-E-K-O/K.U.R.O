using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Kuros.Actors.Heroes;
using Kuros.Companions;
using Kuros.Environments;
using Kuros.Items.World;
using Kuros.Scenes;

public partial class P2TaskProbe
{
    private async Task CheckThrownCompanion(Node2D layout, SamplePlayer player, P2CompanionController partner,
        P2SupportSkillDefinition definition, Func<Vector2, SampleEnemy> spawn)
    {
        var interaction = player.GetChildren().OfType<PlayerItemInteractionComponent>().Single();
        var inventory = player.InventoryComponent!;
        var origin = player.GlobalPosition;
        var grab = interaction.GetNode<Area2D>(interaction.InteractionAreaPath!).GetChildren().OfType<CollisionShape2D>().Single();
        var grabBounds = grab.GlobalTransform * grab.Shape.GetRect();
        var nearby = origin + Vector2.Right * (interaction.PickupRange / 3);
        var branch = definition.Branches.Single(b => b.OverrideHandler is P2ThrownSkillHandler);
        var form = definition.CreateSkill(branch.Id);
        var settings = (P2ThrownSkillHandler)form.Handler!;
        var item = settings.Item!;
        var skeleton = partner.ResolveSpineSprite()!.Get("skeleton_data_res").AsGodotObject();
        var originalFacing = player.FacingRight;
        var originalOutline = partner.VisualGroup!.OutlineColor;
        Node2D HeldRig() => player.FindChildren("*", "SpineSprite", recursive: true, owned: false)
            .OfType<Node2D>().Single(n => n.Get("skeleton_data_res").AsGodotObject() == skeleton
                && !n.IsQueuedForDeletion() && n.IsVisibleInTree());
        var radius = item.GetEffectiveThrowDistance(player.GetThrowableModifiers());
        void Preview(string name, Vector2 at)
        {
            if (DisplayServer.GetName() == "headless") return;
            var viewport = GetViewport();
            var prior = viewport.CanvasTransform;
            viewport.CanvasTransform = new Transform2D(0, viewport.GetVisibleRect().GetCenter() - at);
            SavePreview(name);
            viewport.CanvasTransform = prior;
        }
        P2SupportExecutor Equip()
        {
            var executor = new P2SupportExecutor { AllowLoadoutChanges = true, EquippedSkills = new() { form } };
            partner.AddChild(executor);
            return executor;
        }
        bool Pickup()
        {
            if (!interaction.TryRequestPickup()) return false;
            // 该测试需要同步检查入槽回调，推进无动画的拾取状态一次。
            if (player.StateMachine.CurrentState == interaction.PickupState)
                interaction.PickupState!.PhysicsUpdate(1.0 / 60);
            return inventory.HasFurnitureItem;
        }
        bool StunnedFacing(Vector2 direction) => partner.IsStunned && !partner.IsHit && PlayingOnPartner(partner, "stun")
            && ((Kuros.Fx.IFacingDirectional)partner).FacingRight == (direction.X > 0)
            && partner.ResolveSpineSprite()!.GlobalTransform.X.X * direction.X > 0;
        RigidBodyWorldItemEntity[] Bodies() => GetTree().GetNodesInGroup(WorldItemSpawner.StageWorldItemsGroup)
            .OfType<RigidBodyWorldItemEntity>().Where(r => r.ItemDefinition == item).ToArray();

        await Until(() => partner.CanApproachForSupport);
        partner.GlobalPosition = nearby;
        Check(!Pickup() && partner.Visible, "an unequipped companion is not a pickup");
        var probe = Equip();
        Check(!probe.ManualChoices(origin).Any(), "throwing the companion uses item input only");
        partner.GlobalPosition = new Vector2(origin.X, Mathf.Min(grabBounds.Position.Y, origin.Y - interaction.PickupRange) - 10);
        Check(!Pickup(), "the thrown form requires a nearby companion");
        partner.GlobalPosition = nearby;
        var room = new RoomScope2D { Bounds = new Rect2(-radius, -radius, radius * 2, radius * 2) };
        layout.AddChild(room);
        room.GlobalRotation = 0;
        room.GlobalPosition = origin - Vector2.Right * (radius - interaction.PickupRange / 6);
        Check(!Pickup(), "the thrown form cannot reach through a room boundary");
        room.GlobalPosition = origin;
        room.Bounds = room.Bounds.Grow(radius * 2);

        var tasks = partner.Tasks!;
        bool SameOrder(long id, Vector2 point) => tasks.HasPlayerOrder && tasks.TaskId == id
            && tasks.OrderPosition.IsEqualApprox(point);
        async Task CheckReturn(long id, Vector2 point, string message)
        {
            // 前面的拾取竞争刻意放慢了跟随。这里让同伴按实际移动逻辑走回目标。
            float speed = partner.FollowSpeed;
            partner.FollowSpeed = radius * 2;
            try { await Until(() => !tasks.Active || partner.CanSupportAtStandby); }
            finally { partner.FollowSpeed = speed; }
            Check(SameOrder(id, point) && partner.CanSupportAtStandby
                && partner.GlobalPosition.DistanceTo(point) <= partner.ArriveDistance, message);
        }
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, nearby), "start strict hold near the player");
        await Until(() => tasks.Stage == P2TaskStage.Holding);
        await Frames(2);
        Check(partner.VisualGroup.OutlineColor == originalOutline && !Pickup() && tasks.Active,
            "a strict hold permits neither companion highlighting nor pickup");
        var destination = origin + Vector2.Right * radius;
        partner.GlobalPosition = origin.Lerp(new Vector2(grabBounds.End.X, origin.Y), .60f);
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, destination, allowStandbySupport: true),
            "send the companion to a distant standby point");
        long movingOrder = tasks.TaskId;

        // 让真实家具与玩家的拾取区域重叠，但比玩家身旁的 Yui 更远。
        var cube = GD.Load<PackedScene>("res://scenes/items/Furniture_A_cubeA.tscn")
            .Instantiate<RigidBodyWorldItemEntity>();
        cube.Position = layout.ToLocal(new Vector2(Mathf.Lerp(origin.X, grabBounds.End.X, .85f), origin.Y));
        layout.AddChild(cube);
        var ordinary = cube.ItemDefinition!;
        var cubeHighlight = cube.HighlightOutlineColor;
        await Frames(4);
        Check(player.TestMove(player.GlobalTransform, partner.GlobalPosition - player.GlobalPosition),
            "the furniture base obstructs walking to the closer companion");
        Check(tasks.Stage == P2TaskStage.Accepted && !partner.CanSupportAtStandby
            && partner.VisualGroup.OutlineColor == cubeHighlight && Pickup()
            && inventory.FurnitureSlotStack?.Item == item && IsInstanceValid(cube)
            && SameOrder(movingOrder, destination) && tasks.Stage == P2TaskStage.Suspended,
            "the nearer moving companion wins over furniture and retains the pending destination");
        var pausedAt = partner.GlobalPosition;
        await Frames(4);
        Check(SameOrder(movingOrder, destination) && partner.GlobalPosition.IsEqualApprox(pausedAt)
            && !tasks.CanCommand, "being held pauses movement without losing the order");
        Check(interaction.TryPlaceHeldItem(), "place the companion while en route");
        await CheckReturn(movingOrder, destination, "placing en route continues to the original standby point");
        var standbyPoint = origin.Lerp(new Vector2(grabBounds.End.X, origin.Y), .96f);
        partner.GlobalPosition = standbyPoint;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, standbyPoint, allowStandbySupport: true),
            "send the companion to a point farther than the furniture");
        long standby = tasks.TaskId;
        await Until(() => partner.CanSupportAtStandby);
        bool HoldingHere() => tasks.TaskId == standby && partner.CanSupportAtStandby
            && tasks.OrderPosition.IsEqualApprox(standbyPoint) && partner.GlobalPosition.IsEqualApprox(standbyPoint);
        await Frames(2);
        Check(partner.VisualGroup.OutlineColor == originalOutline,
            "nearer furniture wins the pickup highlight");
        Check(Pickup() && inventory.FurnitureSlotStack?.Item == ordinary && partner.Visible && HoldingHere(),
            "nearer furniture wins without cancelling the companion's standby");
        await Frames(2);
        Check(!Pickup() && partner.Visible && HoldingHere(), "occupied furniture slot leaves standby intact");
        inventory.ClearFurnitureSlot(player);
        await Frames(3);
        Check(HoldingHere() && partner.VisualGroup.OutlineColor == cubeHighlight,
            "an available companion at the standby point gains the white pickup outline");

        // 入槽通知可能同步撤回临时栈，失败时不能改变待命状态。
        bool revoked = false;
        void RevokePickup()
        {
            if (inventory.FurnitureSlotStack?.Item != item) return;
            revoked = true;
            inventory.ClearFurnitureSlot(player);
        }
        inventory.FurnitureSlotChanged += RevokePickup;
        try
        {
            Check(!Pickup() && revoked && partner.Visible && !inventory.HasFurnitureItem && HoldingHere(),
                "revoking the bound stack during pickup preserves the original standby point and order");
        }
        finally { inventory.FurnitureSlotChanged -= RevokePickup; }
        await Frames(2);
        Check(HoldingHere() && Pickup() && SameOrder(standby, standbyPoint) && tasks.Stage == P2TaskStage.Suspended
            && !partner.Visible && inventory.FurnitureSlotStack?.Item == item,
            "picking up a standby companion suspends the same order");
        Check(interaction.TryPlaceHeldItem(), "put down the companion picked up from standby");
        await Frames(2);
        Check(SameOrder(standby, standbyPoint) && partner.Visible && !partner.IsStunned && !inventory.HasFurnitureItem
            && probe.GetSupportSkillCooldownRemainingSeconds() == 0,
            "placing resumes standby travel without stun or cooldown");
        await CheckReturn(standby, standbyPoint, "placing away from standby returns to the same point");

        partner.GlobalPosition = standbyPoint;
        var obstacle = spawn((standbyPoint - origin) * .45f);
        var wall = new StaticBody2D { Name = "Partition" };
        wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = Vector2.One * 12 } });
        layout.AddChild(wall);
        wall.GlobalPosition = origin.Lerp(standbyPoint, .8f);
        Check(tasks.TryCommand(P2TaskKind.MoveTo, destination), "start a movement order behind a wall");
        long moveTo = tasks.TaskId;
        await Frames(3);
        Check(!Pickup() && tasks.Active, "a wall behind an enemy blocks pickup and preserves the move");
        wall.Free();
        await Frames(2);
        Check(Pickup() && SameOrder(moveTo, destination) && !partner.Visible,
            "an enemy alone does not prevent pickup during MoveTo");
        obstacle.Free();
        Check(interaction.TryPlaceHeldItem(), "place the companion after moving past an enemy");
        var slowSpeed = partner.FollowSpeed;
        partner.FollowSpeed = radius * 2;
        await Until(() => !tasks.Active);
        partner.FollowSpeed = slowSpeed;
        Check(tasks.TaskId == moveTo && tasks.Stage == P2TaskStage.Completed
            && partner.GlobalPosition.DistanceTo(destination) <= partner.ArriveDistance,
            "the original one-shot move completes after placing without becoming standby");

        player.FlipFacing(false);
        partner.GlobalPosition = origin + Vector2.Left * interaction.PickupRange;
        await Frames(3);
        Preview("yui-pickup", origin + Vector2.Up * 200);
        Check(partner.VisualGroup.OutlineColor == cubeHighlight,
            "companion pickup matches the white furniture outline");
        Check(Pickup() && inventory.FurnitureSlotStack?.Item == item && !partner.Visible
            && probe.GetSupportSkillCooldownRemainingSeconds() == 0,
            "picking up the original partner fills the furniture slot without consuming cooldown");
        await Frames(15);
        var held = HeldRig();
        Check(partner.VisualGroup.OutlineColor == originalOutline, "pickup restores the partner outline");
        Check(!player.FacingRight && held.GlobalTransform.X.X < 0, "left-facing pickup faces left");
        Preview("yui-held-left", origin + Vector2.Up * 240);
        player.FlipFacing(true);
        await Frames(3);
        Check(HeldRig() == held && held.GlobalTransform.X.X > 0, "held partner follows a right turn without reloading");
        Preview("yui-held", origin + Vector2.Up * 240);
        Check(Kuros.Managers.InventoryTransitData.CaptureFrom(inventory).FurnitureSlot == null,
            "temporary companion cannot be copied into a transit snapshot");
        Check(!partner.IsCompanionAvailable && player.LeftHandItem == item && !partner.Tasks!.CanCommand
            && !inventory.TryExtractFromFurnitureSlot(1, out _, player)
            && player.FindChildren("*", "SpineSprite", recursive: true, owned: false).OfType<Node2D>()
                .Count(n => n.Get("skeleton_data_res").AsGodotObject() == skeleton && n.IsVisibleInTree()) == 1,
            "held companion suspends tasks, prevents extraction and has one visible hand scene");
        var carriedPartner = inventory.FurnitureSlotStack;
        int healthBeforeHit = player.CurrentHealth;
        Check(player.TakeDamage(5, bypassMergeWindow: true)
            && player.StateMachine.CurrentState is Kuros.Actors.Heroes.States.PlayerHitState
            && inventory.FurnitureSlotStack == carriedPartner && !partner.Visible,
            "entering Hit keeps the bound companion in hand");
        await Until(() => player.StateMachine.CurrentState is Kuros.Actors.Heroes.States.PlayerIdleHoldingState);
        await Frames(2);
        Check(inventory.FurnitureSlotStack == carriedPartner && HeldRig().IsVisibleInTree() && !partner.Visible
            && Bodies().Length == 0 && probe.GetSupportSkillCooldownRemainingSeconds() == 0,
            "Hit recovery restores the held companion without launching it or starting cooldown");
        player.RestoreHealth(healthBeforeHit);
        Check(interaction.TryPlaceHeldItem(), "player can put down the companion");
        await Frames(2);
        Check(partner.Visible && !partner.IsStunned && !inventory.HasFurnitureItem && Bodies().Length == 0
            && probe.GetSupportSkillCooldownRemainingSeconds() == 0,
            "placing restores the same partner without leaving a prop, stun or cooldown");
        partner.GlobalPosition = nearby;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, nearby, allowStandbySupport: true),
            "start standby before the room changes");
        await Until(() => partner.CanSupportAtStandby);
        Check(Pickup(), "the placed partner can be picked up again");
        await Frames(3);
        Check(player.FacingRight && HeldRig().GlobalTransform.X.X > 0, "right-facing pickup faces right");
        player.FlipFacing(false);
        await Frames(3);
        Check(HeldRig().GlobalTransform.X.X < 0, "held partner follows a left turn");
        player.FlipFacing(originalFacing);
        room.GlobalPosition += Vector2.Up * room.Bounds.Size.Y;
        await Frames(2);
        Check(partner.Visible && !tasks.Active && !inventory.HasFurnitureItem && probe.GetSupportSkillCooldownRemainingSeconds() == 0,
            "losing the original room cancels suspended standby and releases the held partner without cooldown");
        room.GlobalPosition = origin;
        partner.GlobalPosition = nearby;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, destination, allowStandbySupport: true) && Pickup(),
            "pick up during a new move before explicitly cancelling it");
        tasks.Cancel();
        Check(interaction.TryPlaceHeldItem(), "place the companion after cancelling the suspended order");
        await Frames(2);
        Check(!tasks.Active && tasks.Stage == P2TaskStage.Cancelled,
            "putting the companion down cannot revive a cancelled order");
        partner.GlobalPosition = nearby;
        Check(Pickup() && player.StateMachine!.ChangeState(interaction.ThrowStateName) && probe.EquipSlot(0, ""),
            "unequip the thrown form during player windup");
        Check(partner.Visible && !inventory.HasFurnitureItem && !Pickup()
            && inventory.AddItemSmart(ordinary, 1, player, recordAcquisition: false) == 1,
            "unequip releases the held partner and permits another item");
        await Until(() => player.StateMachine!.CurrentState.Name != interaction.ThrowStateName);
        Check(inventory.FurnitureSlotStack?.Item == ordinary && Bodies().Length == 0,
            "cancelled companion throw cannot use a replacement item");
        inventory.ClearFurnitureSlot(player);
        probe.Free();
        probe = Equip();

        RigidBodyWorldItemEntity Launch()
        {
            partner.GlobalPosition = nearby;
            Check(Pickup() && interaction.TryTriggerThrowAfterAnimation(), "launch companion through furniture throw");
            var body = Bodies().Single();
            Check(body.IsInThrowLifecycle && body.LastDroppedBy == player && !body.IsPickupAvailable
                && !inventory.HasFurnitureItem && !partner.Visible
                && Mathf.IsEqualApprox(probe.GetSupportSkillCooldownRemainingSeconds(), definition.CooldownSeconds),
                "one projectile replaces the held item and starts the branch cooldown at release");
            return body;
        }

        player.FlipFacing(true);
        var direction = Vector2.Right;
        var guard = spawn(direction * (radius * .6f));
        partner.GlobalPosition = nearby;
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, nearby, allowStandbySupport: true),
            "stand by again before a real companion throw");
        long throwOrder = tasks.TaskId;
        await Frames(3);
        int hp = guard.CurrentHealth;
        partner.SetVisualFacing(false);
        var audio = Kuros.Audio.AudioManager.Instance!;
        var sounds = new System.Collections.Generic.List<string>();
        void RecordSound(Kuros.Audio.AudioCue cue, Vector2? position)
        {
            if (cue.CueId.StartsWith("furniture.", StringComparison.Ordinal)) sounds.Add(cue.CueId);
        }
        audio.VoiceStarted += RecordSound;
        Check(partner.CanSupportAtStandby && Pickup() && SameOrder(throwOrder, nearby) && player.StateMachine!.ChangeState(interaction.ThrowStateName),
            "player throw state accepts a companion picked up from standby");
        await Until(() => Bodies().Length != 0);
        var projectile = Bodies().Single();
        Vector2? landed = null;
        projectile.VisibilityChanged += () => landed = projectile.PlatformGroundPosition;
        await Frames(3);
        var rig = projectile.FindChildren("*", "SpineSprite", recursive: true, owned: false).OfType<Node2D>().Single();
        var track = rig.Call("get_state").AsGodotObject()?.Call("get_current", 0).AsGodotObject();
        var clip = track?.Call("get_animation").AsGodotObject()?.Call("get_name").AsString();
        Check(rig.IsVisibleInTree() && rig.Get("skeleton_data_res").AsGodotObject() == skeleton
            && (clip is "thrown" or "move") && rig.GlobalTransform.X.X * direction.X > 0,
            "the in-flight companion uses her rig, flight animation and actual direction");
        Preview("yui-thrown", origin + direction * (radius * .3f) + Vector2.Up * 240);
        await Until(() => guard.CurrentHealth < hp || partner.Visible);
        Check(guard.CurrentHealth < hp && !partner.Visible && !partner.IsStunned && SameOrder(throwOrder, nearby),
            "impact damages the enemy before the companion returns from the bounce");
        await Until(() => partner.Visible && landed.HasValue && !IsInstanceValid(projectile));
        audio.VoiceStarted -= RecordSound;
        Check(sounds.SequenceEqual(new[] { "furniture.yui.pickup", "furniture.yui.throw", "furniture.yui.land" }),
            $"companion sounds play once in order without furniture damage cues ({string.Join(", ", sounds)})");
        Check(SameOrder(throwOrder, nearby) && StunnedFacing(direction) && Bodies().Length == 0
            && partner.GlobalPosition.DistanceTo(landed!.Value) < 1,
            "a right throw restores the partner facing right at the actual landing point after bouncing back");
        await Frames(10);
        Check(tasks.Stage == P2TaskStage.Suspended && partner.GlobalPosition.DistanceTo(landed!.Value) < 1,
            "the partner waits at the landing point during stun");
        Preview("yui-landed", partner.GlobalPosition + Vector2.Up * 230);
        guard.Free();
        await Until(() => !partner.IsStunned);
        await CheckReturn(throwOrder, nearby, "after impact and stun the companion returns to the original standby point");
        Check(probe.GetSupportSkillCooldownRemainingSeconds() > 0 && !Pickup(),
            "resuming standby does not reset the pickup cooldown");
        probe._PhysicsProcess(definition.CooldownSeconds);
        // 拾起前 P2 朝右，玩家向左投空，离手后又转向右侧。
        partner.SetVisualFacing(true);
        player.FlipFacing(false);
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, destination, allowStandbySupport: true),
            "send the companion to a new point before a left throw");
        long missOrder = tasks.TaskId;
        var miss = Launch();
        Check(miss.ThrowDirection == Vector2.Left, "the unobstructed throw launches left");
        player.FlipFacing(true);
        await Until(() => partner.Visible && !IsInstanceValid(miss));
        Check(partner.IsStunned && (partner.GlobalPosition - origin).Dot(Vector2.Left) > radius / 2,
            "an unobstructed throw also restores and stuns the partner at the landing point");
        Check(StunnedFacing(Vector2.Left), "a left throw lands facing left even after the player turns right");
        await Frames(10);
        Check(StunnedFacing(Vector2.Left), "the partner keeps facing left during landing stun");
        Preview("yui-landed-left", (partner.GlobalPosition + origin) / 2 + Vector2.Up * 230);
        // 使用刚才真实投空的世界落点，家具在脚本抛物线之外还受刚体积分影响。
        var actualLanding = partner.GlobalPosition;
        await Until(() => !partner.IsStunned);
        await CheckReturn(missOrder, destination, "an unobstructed throw during travel resumes the same order");
        tasks.Cancel();
        probe._PhysicsProcess(definition.CooldownSeconds);
        var pit = new FallRegion();
        var zone = new FallHazardArea();
        zone.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = Vector2.One * (radius * .4f) } });
        pit.AddChild(zone);
        layout.AddChild(pit);
        pit.GlobalPosition = actualLanding;
        await Frames(3);
        player.FlipFacing(false);
        var overPit = Launch();
        bool fell = false;
        overPit.GetChildren().OfType<GroundObjectController>().Single().FallStarted += () => fell = true;
        await Until(() => partner.Visible && !IsInstanceValid(overPit));
        Check(fell && FallPhysics.Query(player.GetWorld2D(), pit.GlobalPosition).Hazard == pit
            && FallPhysics.Query(player.GetWorld2D(), partner.GlobalPosition).Hazard == null
            && partner.GlobalPosition.DistanceTo(pit.GlobalPosition) < radius / 2 && !inventory.HasFurnitureItem,
            "a pit returns the same companion to nearby supported ground");
        pit.Free();
        player.FlipFacing(originalFacing);
        await Until(() => partner.CanApproachForSupport);
        probe._PhysicsProcess(definition.CooldownSeconds);
        Launch().QueueFree();
        await Frames(3);
        Check(partner.Visible && !inventory.HasFurnitureItem && Bodies().Length == 0,
            "unloading a flying prop cannot strand the original companion");
        partner.GlobalPosition = nearby;
        probe._PhysicsProcess(definition.CooldownSeconds);
        Check(tasks.TryCommand(P2TaskKind.HoldPosition, destination, allowStandbySupport: true) && Pickup(),
            "pick up en route before unloading the order's room");
        room.Free();
        await Frames(3);
        Check(partner.Visible && !tasks.Active && !inventory.HasFurnitureItem,
            "unloading the room clears both the held companion and the suspended order");
        probe.Free();
    }
}
